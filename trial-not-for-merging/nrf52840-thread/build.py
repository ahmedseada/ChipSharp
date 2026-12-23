# build.py <variant>...: compiles OpenThread, mbedTLS and the radio driver for the nRF52840 with ChipSharp's clang and
# flags into $WORK/out/lib<variant>.a. build.sh calls it. Variants: mtd (end device) and ftd (router); with j, joining by
# code too. With BIG=1 the names end in big (32 children, 160 buffers), with COMM=1 in comm (the trial's commissioner)
import re, shutil, subprocess, sys, os
from concurrent.futures import ThreadPoolExecutor
H=os.path.dirname(os.path.abspath(__file__)); W=os.environ['WORK']; R=os.path.abspath(os.environ['OT_NRF528XX']); O=R+'/openthread'; N=R+'/third_party/NordicSemiconductor'
B=os.environ['CHIPSHARP_LLVM_BIN']+'/'
CHIP=['--target=thumbv7em-none-eabihf','-mcpu=cortex-m4','-mfpu=fpv4-sp-d16','-mfloat-abi=hard','-ffreestanding','-fno-builtin',
 '-ffunction-sections','-fdata-sections','-ffp-contract=off','-fno-unwind-tables','-fno-asynchronous-unwind-tables','-Wno-macro-redefined']
VAR={'mtd':(0,0),'mtdj':(0,1),'ftd':(1,0),'ftdj':(1,1)}
COMM=['-DTRIAL_COMMISSIONER','-DOPENTHREAD_CONFIG_COMMISSIONER_ENABLE=1'] if os.environ.get("COMM") else []
if COMM: VAR={k+"comm":v for k,v in VAR.items()}
if os.environ.get("BIG"): VAR={k+"big":v for k,v in VAR.items()}
BIG=["-DOPENTHREAD_CONFIG_MLE_MAX_CHILDREN=32","-DOPENTHREAD_CONFIG_NUM_MESSAGE_BUFFERS=160","-DOPENTHREAD_CONFIG_TMF_ADDRESS_CACHE_ENTRIES=32","-DOPENTHREAD_CONFIG_MLE_IP_ADDRS_PER_CHILD=6"] if os.environ.get("BIG") else []
def ot(v):
    f,j=VAR[v]
    return [f'-DOPENTHREAD_FTD={f}',f'-DOPENTHREAD_MTD={1-f}','-DOPENTHREAD_RADIO=0','-DPACKAGE_NAME="OPENTHREAD"','-DPACKAGE_VERSION="cbb66cc0"',f'-DCHIPSHARP_THREAD_CODES={j}',
     '-DOPENTHREAD_PROJECT_CORE_CONFIG_FILE="chipsharp_openthread_config.h"','-DMBEDTLS_CONFIG_FILE="mbedtls-config.h"',
     *BIG,*COMM,'-I'+H+'/port/libc','-I'+H+'/port','-I'+O+'/include','-I'+O+'/src','-I'+O+'/src/include','-I'+O+'/src/core','-I'+O+'/third_party/mbedtls','-I'+O+'/third_party/mbedtls/repo/include']
def sources():
    t=open(O+'/src/core/CMakeLists.txt').read()
    c=re.search(r'^set\(COMMON_SOURCES(.*?)^\)',t,re.S|re.M).group(1).split()
    core=[O+'/src/core/'+f for f in c if f.endswith('.cpp')]
    lib=[O+'/src/lib/platform/'+f for f in os.listdir(O+'/src/lib/platform') if f.endswith(('.c','.cpp'))]
    mb=O+'/third_party/mbedtls/repo/library/'
    tls=[mb+f for f in sorted(os.listdir(mb)) if f.endswith('.c')]
    t=open(N+'/CMakeLists.txt').read()
    rad=[]
    for s in ('RADIO_DRIVER_SOURCES','SINGLE_PHY_SOURCES'):
        rad+= re.search(r'^set\('+s+r'(.*?)^\)',t,re.S|re.M).group(1).split()
    skip=('nrf_802154_clock_ot.c','nrf_fem_three_pin_gpio.c')
    return core+lib,tls,[N+'/'+f for f in rad if not f.endswith(skip)]
RAD=['-DNRF52840_XXAA','-DNRF_802154_PROJECT_CONFIG="chipsharp_radio_config.h"','-DRAAL_SINGLE_PHY=1','-DENABLE_FEM=0','-DNDEBUG','-I'+H+'/port','-I'+W+'/cmsis']+\
 ['-I'+N+'/'+d for d in ('drivers/radio','drivers/radio/fem','drivers/radio/mac_features','drivers/radio/mac_features/ack_generator','drivers/radio/platform/temperature','drivers/radio/platform/lp_timer','drivers/radio/rsch','drivers/radio/rsch/raal','nrfx','nrfx/hal','nrfx/mdk','nrfx/soc')]
def cc(src,v,extra,out):
    cpp=src.endswith('.cpp'); o=out+'/'+re.sub(r'[^A-Za-z0-9]','_',src.replace(R+'/','').replace(H+'/','').replace(S,''))+'.o'
    a=[B+('clang++' if cpp else 'clang'),*CHIP,'-Os','-c',src,'-o',o,*(['-std=c++17','-fno-exceptions','-fno-rtti','-fno-threadsafe-statics'] if cpp else ['-std=gnu11']),*ot(v),*extra]
    p=subprocess.run(a,capture_output=True,text=True); return src,o,p.returncode,p.stderr
PLAT=[R+'/src/src/'+f for f in ('radio.c','alarm.c','entropy.c','temp.c','flash.c','flash_nosd.c','misc.c')]+[O+'/examples/platforms/utils/'+f for f in ('mac_frame.cpp','link_metrics.cpp','soft_source_match_table.c')]+\
 [N+'/nrfx/drivers/src/nrfx_nvmc.c',H+'/port/chipsharp_openthread_libc.c',H+'/port/nrf52840_thread.c']
S=W+'/repo/src/ChipSharp.Runtime.Shared/'
CORE=[S+'chipsharp_thread.c',S+'chipsharp_thread_openthread.c']
PF=RAD+['-DNRFX_NVMC_ENABLED=1','-I'+R+'/src/src','-I'+O+'/examples/platforms','-I'+N+'/drivers/radio/platform/clock','-I'+N+'/nrfx/drivers/include']
if __name__=='__main__':
    core,tls,rad=sources(); failed=0
    # Arm's CMSIS (BSD-3-Clause) as ot-nrf528xx has it, less the "vfpcc" clobber, a name clang does not take
    shutil.copytree(N+'/cmsis',W+'/cmsis',dirs_exist_ok=True)
    t=open(W+'/cmsis/cmsis_gcc.h').read(); open(W+'/cmsis/cmsis_gcc.h','w').write(t.replace(' : "vfpcc"',''))
    for v in sys.argv[1:]:
        out=W+'/out/'+v; os.makedirs(out,exist_ok=True); bad=0; warn=0
        jobs=[(s,v,[],out) for s in core]+[(s,v,['-I'+O+'/third_party/mbedtls/repo/library'],out) for s in tls]+[(s,v,RAD,out) for s in rad]+[(s,v,PF,out) for s in PLAT+CORE]
        with ThreadPoolExecutor(4) as ex: res=list(ex.map(lambda j:cc(*j),jobs))
        for s,o,rc,err in res:
            if rc: bad+=1; print('FAIL',s.replace(R+'/',''),'\n   ','\n    '.join([l for l in err.splitlines() if 'error' in l][:3]))
            elif 'warning' in err: warn+=1
        ar=W+'/out/lib'+v+'.a'
        if os.path.exists(ar): os.remove(ar)
        if not bad: subprocess.run([B+'llvm-ar','rcs',ar,*[r[1] for r in res]],check=True)
        print(v,'files',len(res),'failed',bad,'with warnings',warn)
        failed+=bad
    sys.exit(1 if failed else 0)
