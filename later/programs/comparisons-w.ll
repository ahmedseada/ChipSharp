target triple = "avr"
define i8 @scmp_8_8_0(i8 %x) {
 %r = call i8 @llvm.scmp.i8.i8(i8 %x, i8 127)
 ret i8 %r
}
define i16 @scmp_16_8_0(i8 %x) {
 %r = call i16 @llvm.scmp.i16.i8(i8 %x, i8 127)
 ret i16 %r
}
define i8 @smax_8_0(i8 %x) {
 %r = call i8 @llvm.smax.i8(i8 %x, i8 127)
 ret i8 %r
}
define i8 @smin_8_0(i8 %x) {
 %r = call i8 @llvm.smin.i8(i8 %x, i8 127)
 ret i8 %r
}
define i8 @sadd.sat_8_0(i8 %x) {
 %r = call i8 @llvm.sadd.sat.i8(i8 %x, i8 127)
 ret i8 %r
}
define i8 @ssub.sat_8_0(i8 %x) {
 %r = call i8 @llvm.ssub.sat.i8(i8 %x, i8 127)
 ret i8 %r
}
define i8 @saddo_8_0(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.sadd.with.overflow.i8(i8 %x, i8 127)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ssubo_8_0(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.ssub.with.overflow.i8(i8 %x, i8 127)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @smulo_8_0(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.smul.with.overflow.i8(i8 %x, i8 127)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sgt_8_0(i8 %x, i8 %a, i8 %b) {
 %c = icmp sgt i8 %x, 127
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sge_8_0(i8 %x, i8 %a, i8 %b) {
 %c = icmp sge i8 %x, 127
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @slt_8_0(i8 %x, i8 %a, i8 %b) {
 %c = icmp slt i8 %x, 127
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sle_8_0(i8 %x, i8 %a, i8 %b) {
 %c = icmp sle i8 %x, 127
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @scmp_8_8_1(i8 %x) {
 %r = call i8 @llvm.scmp.i8.i8(i8 %x, i8 -128)
 ret i8 %r
}
define i16 @scmp_16_8_1(i8 %x) {
 %r = call i16 @llvm.scmp.i16.i8(i8 %x, i8 -128)
 ret i16 %r
}
define i8 @smax_8_1(i8 %x) {
 %r = call i8 @llvm.smax.i8(i8 %x, i8 -128)
 ret i8 %r
}
define i8 @smin_8_1(i8 %x) {
 %r = call i8 @llvm.smin.i8(i8 %x, i8 -128)
 ret i8 %r
}
define i8 @sadd.sat_8_1(i8 %x) {
 %r = call i8 @llvm.sadd.sat.i8(i8 %x, i8 -128)
 ret i8 %r
}
define i8 @ssub.sat_8_1(i8 %x) {
 %r = call i8 @llvm.ssub.sat.i8(i8 %x, i8 -128)
 ret i8 %r
}
define i8 @saddo_8_1(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.sadd.with.overflow.i8(i8 %x, i8 -128)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ssubo_8_1(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.ssub.with.overflow.i8(i8 %x, i8 -128)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @smulo_8_1(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.smul.with.overflow.i8(i8 %x, i8 -128)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sgt_8_1(i8 %x, i8 %a, i8 %b) {
 %c = icmp sgt i8 %x, -128
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sge_8_1(i8 %x, i8 %a, i8 %b) {
 %c = icmp sge i8 %x, -128
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @slt_8_1(i8 %x, i8 %a, i8 %b) {
 %c = icmp slt i8 %x, -128
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sle_8_1(i8 %x, i8 %a, i8 %b) {
 %c = icmp sle i8 %x, -128
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @scmp_8_8_2(i8 %x) {
 %r = call i8 @llvm.scmp.i8.i8(i8 %x, i8 126)
 ret i8 %r
}
define i16 @scmp_16_8_2(i8 %x) {
 %r = call i16 @llvm.scmp.i16.i8(i8 %x, i8 126)
 ret i16 %r
}
define i8 @smax_8_2(i8 %x) {
 %r = call i8 @llvm.smax.i8(i8 %x, i8 126)
 ret i8 %r
}
define i8 @smin_8_2(i8 %x) {
 %r = call i8 @llvm.smin.i8(i8 %x, i8 126)
 ret i8 %r
}
define i8 @sadd.sat_8_2(i8 %x) {
 %r = call i8 @llvm.sadd.sat.i8(i8 %x, i8 126)
 ret i8 %r
}
define i8 @ssub.sat_8_2(i8 %x) {
 %r = call i8 @llvm.ssub.sat.i8(i8 %x, i8 126)
 ret i8 %r
}
define i8 @saddo_8_2(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.sadd.with.overflow.i8(i8 %x, i8 126)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ssubo_8_2(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.ssub.with.overflow.i8(i8 %x, i8 126)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @smulo_8_2(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.smul.with.overflow.i8(i8 %x, i8 126)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sgt_8_2(i8 %x, i8 %a, i8 %b) {
 %c = icmp sgt i8 %x, 126
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sge_8_2(i8 %x, i8 %a, i8 %b) {
 %c = icmp sge i8 %x, 126
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @slt_8_2(i8 %x, i8 %a, i8 %b) {
 %c = icmp slt i8 %x, 126
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sle_8_2(i8 %x, i8 %a, i8 %b) {
 %c = icmp sle i8 %x, 126
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @scmp_8_8_3(i8 %x) {
 %r = call i8 @llvm.scmp.i8.i8(i8 %x, i8 5)
 ret i8 %r
}
define i16 @scmp_16_8_3(i8 %x) {
 %r = call i16 @llvm.scmp.i16.i8(i8 %x, i8 5)
 ret i16 %r
}
define i8 @smax_8_3(i8 %x) {
 %r = call i8 @llvm.smax.i8(i8 %x, i8 5)
 ret i8 %r
}
define i8 @smin_8_3(i8 %x) {
 %r = call i8 @llvm.smin.i8(i8 %x, i8 5)
 ret i8 %r
}
define i8 @sadd.sat_8_3(i8 %x) {
 %r = call i8 @llvm.sadd.sat.i8(i8 %x, i8 5)
 ret i8 %r
}
define i8 @ssub.sat_8_3(i8 %x) {
 %r = call i8 @llvm.ssub.sat.i8(i8 %x, i8 5)
 ret i8 %r
}
define i8 @saddo_8_3(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.sadd.with.overflow.i8(i8 %x, i8 5)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ssubo_8_3(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.ssub.with.overflow.i8(i8 %x, i8 5)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @smulo_8_3(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.smul.with.overflow.i8(i8 %x, i8 5)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sgt_8_3(i8 %x, i8 %a, i8 %b) {
 %c = icmp sgt i8 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sge_8_3(i8 %x, i8 %a, i8 %b) {
 %c = icmp sge i8 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @slt_8_3(i8 %x, i8 %a, i8 %b) {
 %c = icmp slt i8 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sle_8_3(i8 %x, i8 %a, i8 %b) {
 %c = icmp sle i8 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ucmp_8_8_0(i8 %x) {
 %r = call i8 @llvm.ucmp.i8.i8(i8 %x, i8 -1)
 ret i8 %r
}
define i16 @ucmp_16_8_0(i8 %x) {
 %r = call i16 @llvm.ucmp.i16.i8(i8 %x, i8 -1)
 ret i16 %r
}
define i8 @umax_8_0(i8 %x) {
 %r = call i8 @llvm.umax.i8(i8 %x, i8 -1)
 ret i8 %r
}
define i8 @umin_8_0(i8 %x) {
 %r = call i8 @llvm.umin.i8(i8 %x, i8 -1)
 ret i8 %r
}
define i8 @uadd.sat_8_0(i8 %x) {
 %r = call i8 @llvm.uadd.sat.i8(i8 %x, i8 -1)
 ret i8 %r
}
define i8 @usub.sat_8_0(i8 %x) {
 %r = call i8 @llvm.usub.sat.i8(i8 %x, i8 -1)
 ret i8 %r
}
define i8 @uaddo_8_0(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.uadd.with.overflow.i8(i8 %x, i8 -1)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @usubo_8_0(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.usub.with.overflow.i8(i8 %x, i8 -1)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @umulo_8_0(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.umul.with.overflow.i8(i8 %x, i8 -1)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ugt_8_0(i8 %x, i8 %a, i8 %b) {
 %c = icmp ugt i8 %x, -1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @uge_8_0(i8 %x, i8 %a, i8 %b) {
 %c = icmp uge i8 %x, -1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ult_8_0(i8 %x, i8 %a, i8 %b) {
 %c = icmp ult i8 %x, -1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ule_8_0(i8 %x, i8 %a, i8 %b) {
 %c = icmp ule i8 %x, -1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ucmp_8_8_1(i8 %x) {
 %r = call i8 @llvm.ucmp.i8.i8(i8 %x, i8 0)
 ret i8 %r
}
define i16 @ucmp_16_8_1(i8 %x) {
 %r = call i16 @llvm.ucmp.i16.i8(i8 %x, i8 0)
 ret i16 %r
}
define i8 @umax_8_1(i8 %x) {
 %r = call i8 @llvm.umax.i8(i8 %x, i8 0)
 ret i8 %r
}
define i8 @umin_8_1(i8 %x) {
 %r = call i8 @llvm.umin.i8(i8 %x, i8 0)
 ret i8 %r
}
define i8 @uadd.sat_8_1(i8 %x) {
 %r = call i8 @llvm.uadd.sat.i8(i8 %x, i8 0)
 ret i8 %r
}
define i8 @usub.sat_8_1(i8 %x) {
 %r = call i8 @llvm.usub.sat.i8(i8 %x, i8 0)
 ret i8 %r
}
define i8 @uaddo_8_1(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.uadd.with.overflow.i8(i8 %x, i8 0)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @usubo_8_1(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.usub.with.overflow.i8(i8 %x, i8 0)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @umulo_8_1(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.umul.with.overflow.i8(i8 %x, i8 0)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ugt_8_1(i8 %x, i8 %a, i8 %b) {
 %c = icmp ugt i8 %x, 0
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @uge_8_1(i8 %x, i8 %a, i8 %b) {
 %c = icmp uge i8 %x, 0
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ult_8_1(i8 %x, i8 %a, i8 %b) {
 %c = icmp ult i8 %x, 0
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ule_8_1(i8 %x, i8 %a, i8 %b) {
 %c = icmp ule i8 %x, 0
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ucmp_8_8_2(i8 %x) {
 %r = call i8 @llvm.ucmp.i8.i8(i8 %x, i8 -2)
 ret i8 %r
}
define i16 @ucmp_16_8_2(i8 %x) {
 %r = call i16 @llvm.ucmp.i16.i8(i8 %x, i8 -2)
 ret i16 %r
}
define i8 @umax_8_2(i8 %x) {
 %r = call i8 @llvm.umax.i8(i8 %x, i8 -2)
 ret i8 %r
}
define i8 @umin_8_2(i8 %x) {
 %r = call i8 @llvm.umin.i8(i8 %x, i8 -2)
 ret i8 %r
}
define i8 @uadd.sat_8_2(i8 %x) {
 %r = call i8 @llvm.uadd.sat.i8(i8 %x, i8 -2)
 ret i8 %r
}
define i8 @usub.sat_8_2(i8 %x) {
 %r = call i8 @llvm.usub.sat.i8(i8 %x, i8 -2)
 ret i8 %r
}
define i8 @uaddo_8_2(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.uadd.with.overflow.i8(i8 %x, i8 -2)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @usubo_8_2(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.usub.with.overflow.i8(i8 %x, i8 -2)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @umulo_8_2(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.umul.with.overflow.i8(i8 %x, i8 -2)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ugt_8_2(i8 %x, i8 %a, i8 %b) {
 %c = icmp ugt i8 %x, -2
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @uge_8_2(i8 %x, i8 %a, i8 %b) {
 %c = icmp uge i8 %x, -2
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ult_8_2(i8 %x, i8 %a, i8 %b) {
 %c = icmp ult i8 %x, -2
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ule_8_2(i8 %x, i8 %a, i8 %b) {
 %c = icmp ule i8 %x, -2
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ucmp_8_8_3(i8 %x) {
 %r = call i8 @llvm.ucmp.i8.i8(i8 %x, i8 5)
 ret i8 %r
}
define i16 @ucmp_16_8_3(i8 %x) {
 %r = call i16 @llvm.ucmp.i16.i8(i8 %x, i8 5)
 ret i16 %r
}
define i8 @umax_8_3(i8 %x) {
 %r = call i8 @llvm.umax.i8(i8 %x, i8 5)
 ret i8 %r
}
define i8 @umin_8_3(i8 %x) {
 %r = call i8 @llvm.umin.i8(i8 %x, i8 5)
 ret i8 %r
}
define i8 @uadd.sat_8_3(i8 %x) {
 %r = call i8 @llvm.uadd.sat.i8(i8 %x, i8 5)
 ret i8 %r
}
define i8 @usub.sat_8_3(i8 %x) {
 %r = call i8 @llvm.usub.sat.i8(i8 %x, i8 5)
 ret i8 %r
}
define i8 @uaddo_8_3(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.uadd.with.overflow.i8(i8 %x, i8 5)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @usubo_8_3(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.usub.with.overflow.i8(i8 %x, i8 5)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @umulo_8_3(i8 %x, i8 %a, i8 %b) {
 %r = call {i8, i1} @llvm.umul.with.overflow.i8(i8 %x, i8 5)
 %c = extractvalue {i8, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ugt_8_3(i8 %x, i8 %a, i8 %b) {
 %c = icmp ugt i8 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @uge_8_3(i8 %x, i8 %a, i8 %b) {
 %c = icmp uge i8 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ult_8_3(i8 %x, i8 %a, i8 %b) {
 %c = icmp ult i8 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ule_8_3(i8 %x, i8 %a, i8 %b) {
 %c = icmp ule i8 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @scmp_8_16_0(i16 %x) {
 %r = call i8 @llvm.scmp.i8.i16(i16 %x, i16 32767)
 ret i8 %r
}
define i16 @scmp_16_16_0(i16 %x) {
 %r = call i16 @llvm.scmp.i16.i16(i16 %x, i16 32767)
 ret i16 %r
}
define i16 @smax_16_0(i16 %x) {
 %r = call i16 @llvm.smax.i16(i16 %x, i16 32767)
 ret i16 %r
}
define i16 @smin_16_0(i16 %x) {
 %r = call i16 @llvm.smin.i16(i16 %x, i16 32767)
 ret i16 %r
}
define i16 @sadd.sat_16_0(i16 %x) {
 %r = call i16 @llvm.sadd.sat.i16(i16 %x, i16 32767)
 ret i16 %r
}
define i16 @ssub.sat_16_0(i16 %x) {
 %r = call i16 @llvm.ssub.sat.i16(i16 %x, i16 32767)
 ret i16 %r
}
define i8 @saddo_16_0(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.sadd.with.overflow.i16(i16 %x, i16 32767)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ssubo_16_0(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.ssub.with.overflow.i16(i16 %x, i16 32767)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @smulo_16_0(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.smul.with.overflow.i16(i16 %x, i16 32767)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sgt_16_0(i16 %x, i8 %a, i8 %b) {
 %c = icmp sgt i16 %x, 32767
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sge_16_0(i16 %x, i8 %a, i8 %b) {
 %c = icmp sge i16 %x, 32767
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @slt_16_0(i16 %x, i8 %a, i8 %b) {
 %c = icmp slt i16 %x, 32767
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sle_16_0(i16 %x, i8 %a, i8 %b) {
 %c = icmp sle i16 %x, 32767
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @scmp_8_16_1(i16 %x) {
 %r = call i8 @llvm.scmp.i8.i16(i16 %x, i16 -32768)
 ret i8 %r
}
define i16 @scmp_16_16_1(i16 %x) {
 %r = call i16 @llvm.scmp.i16.i16(i16 %x, i16 -32768)
 ret i16 %r
}
define i16 @smax_16_1(i16 %x) {
 %r = call i16 @llvm.smax.i16(i16 %x, i16 -32768)
 ret i16 %r
}
define i16 @smin_16_1(i16 %x) {
 %r = call i16 @llvm.smin.i16(i16 %x, i16 -32768)
 ret i16 %r
}
define i16 @sadd.sat_16_1(i16 %x) {
 %r = call i16 @llvm.sadd.sat.i16(i16 %x, i16 -32768)
 ret i16 %r
}
define i16 @ssub.sat_16_1(i16 %x) {
 %r = call i16 @llvm.ssub.sat.i16(i16 %x, i16 -32768)
 ret i16 %r
}
define i8 @saddo_16_1(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.sadd.with.overflow.i16(i16 %x, i16 -32768)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ssubo_16_1(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.ssub.with.overflow.i16(i16 %x, i16 -32768)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @smulo_16_1(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.smul.with.overflow.i16(i16 %x, i16 -32768)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sgt_16_1(i16 %x, i8 %a, i8 %b) {
 %c = icmp sgt i16 %x, -32768
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sge_16_1(i16 %x, i8 %a, i8 %b) {
 %c = icmp sge i16 %x, -32768
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @slt_16_1(i16 %x, i8 %a, i8 %b) {
 %c = icmp slt i16 %x, -32768
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sle_16_1(i16 %x, i8 %a, i8 %b) {
 %c = icmp sle i16 %x, -32768
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @scmp_8_16_2(i16 %x) {
 %r = call i8 @llvm.scmp.i8.i16(i16 %x, i16 32766)
 ret i8 %r
}
define i16 @scmp_16_16_2(i16 %x) {
 %r = call i16 @llvm.scmp.i16.i16(i16 %x, i16 32766)
 ret i16 %r
}
define i16 @smax_16_2(i16 %x) {
 %r = call i16 @llvm.smax.i16(i16 %x, i16 32766)
 ret i16 %r
}
define i16 @smin_16_2(i16 %x) {
 %r = call i16 @llvm.smin.i16(i16 %x, i16 32766)
 ret i16 %r
}
define i16 @sadd.sat_16_2(i16 %x) {
 %r = call i16 @llvm.sadd.sat.i16(i16 %x, i16 32766)
 ret i16 %r
}
define i16 @ssub.sat_16_2(i16 %x) {
 %r = call i16 @llvm.ssub.sat.i16(i16 %x, i16 32766)
 ret i16 %r
}
define i8 @saddo_16_2(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.sadd.with.overflow.i16(i16 %x, i16 32766)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ssubo_16_2(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.ssub.with.overflow.i16(i16 %x, i16 32766)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @smulo_16_2(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.smul.with.overflow.i16(i16 %x, i16 32766)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sgt_16_2(i16 %x, i8 %a, i8 %b) {
 %c = icmp sgt i16 %x, 32766
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sge_16_2(i16 %x, i8 %a, i8 %b) {
 %c = icmp sge i16 %x, 32766
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @slt_16_2(i16 %x, i8 %a, i8 %b) {
 %c = icmp slt i16 %x, 32766
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sle_16_2(i16 %x, i8 %a, i8 %b) {
 %c = icmp sle i16 %x, 32766
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @scmp_8_16_3(i16 %x) {
 %r = call i8 @llvm.scmp.i8.i16(i16 %x, i16 5)
 ret i8 %r
}
define i16 @scmp_16_16_3(i16 %x) {
 %r = call i16 @llvm.scmp.i16.i16(i16 %x, i16 5)
 ret i16 %r
}
define i16 @smax_16_3(i16 %x) {
 %r = call i16 @llvm.smax.i16(i16 %x, i16 5)
 ret i16 %r
}
define i16 @smin_16_3(i16 %x) {
 %r = call i16 @llvm.smin.i16(i16 %x, i16 5)
 ret i16 %r
}
define i16 @sadd.sat_16_3(i16 %x) {
 %r = call i16 @llvm.sadd.sat.i16(i16 %x, i16 5)
 ret i16 %r
}
define i16 @ssub.sat_16_3(i16 %x) {
 %r = call i16 @llvm.ssub.sat.i16(i16 %x, i16 5)
 ret i16 %r
}
define i8 @saddo_16_3(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.sadd.with.overflow.i16(i16 %x, i16 5)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ssubo_16_3(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.ssub.with.overflow.i16(i16 %x, i16 5)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @smulo_16_3(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.smul.with.overflow.i16(i16 %x, i16 5)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sgt_16_3(i16 %x, i8 %a, i8 %b) {
 %c = icmp sgt i16 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sge_16_3(i16 %x, i8 %a, i8 %b) {
 %c = icmp sge i16 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @slt_16_3(i16 %x, i8 %a, i8 %b) {
 %c = icmp slt i16 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sle_16_3(i16 %x, i8 %a, i8 %b) {
 %c = icmp sle i16 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ucmp_8_16_0(i16 %x) {
 %r = call i8 @llvm.ucmp.i8.i16(i16 %x, i16 -1)
 ret i8 %r
}
define i16 @ucmp_16_16_0(i16 %x) {
 %r = call i16 @llvm.ucmp.i16.i16(i16 %x, i16 -1)
 ret i16 %r
}
define i16 @umax_16_0(i16 %x) {
 %r = call i16 @llvm.umax.i16(i16 %x, i16 -1)
 ret i16 %r
}
define i16 @umin_16_0(i16 %x) {
 %r = call i16 @llvm.umin.i16(i16 %x, i16 -1)
 ret i16 %r
}
define i16 @uadd.sat_16_0(i16 %x) {
 %r = call i16 @llvm.uadd.sat.i16(i16 %x, i16 -1)
 ret i16 %r
}
define i16 @usub.sat_16_0(i16 %x) {
 %r = call i16 @llvm.usub.sat.i16(i16 %x, i16 -1)
 ret i16 %r
}
define i8 @uaddo_16_0(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.uadd.with.overflow.i16(i16 %x, i16 -1)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @usubo_16_0(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.usub.with.overflow.i16(i16 %x, i16 -1)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @umulo_16_0(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.umul.with.overflow.i16(i16 %x, i16 -1)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ugt_16_0(i16 %x, i8 %a, i8 %b) {
 %c = icmp ugt i16 %x, -1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @uge_16_0(i16 %x, i8 %a, i8 %b) {
 %c = icmp uge i16 %x, -1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ult_16_0(i16 %x, i8 %a, i8 %b) {
 %c = icmp ult i16 %x, -1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ule_16_0(i16 %x, i8 %a, i8 %b) {
 %c = icmp ule i16 %x, -1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ucmp_8_16_1(i16 %x) {
 %r = call i8 @llvm.ucmp.i8.i16(i16 %x, i16 0)
 ret i8 %r
}
define i16 @ucmp_16_16_1(i16 %x) {
 %r = call i16 @llvm.ucmp.i16.i16(i16 %x, i16 0)
 ret i16 %r
}
define i16 @umax_16_1(i16 %x) {
 %r = call i16 @llvm.umax.i16(i16 %x, i16 0)
 ret i16 %r
}
define i16 @umin_16_1(i16 %x) {
 %r = call i16 @llvm.umin.i16(i16 %x, i16 0)
 ret i16 %r
}
define i16 @uadd.sat_16_1(i16 %x) {
 %r = call i16 @llvm.uadd.sat.i16(i16 %x, i16 0)
 ret i16 %r
}
define i16 @usub.sat_16_1(i16 %x) {
 %r = call i16 @llvm.usub.sat.i16(i16 %x, i16 0)
 ret i16 %r
}
define i8 @uaddo_16_1(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.uadd.with.overflow.i16(i16 %x, i16 0)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @usubo_16_1(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.usub.with.overflow.i16(i16 %x, i16 0)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @umulo_16_1(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.umul.with.overflow.i16(i16 %x, i16 0)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ugt_16_1(i16 %x, i8 %a, i8 %b) {
 %c = icmp ugt i16 %x, 0
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @uge_16_1(i16 %x, i8 %a, i8 %b) {
 %c = icmp uge i16 %x, 0
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ult_16_1(i16 %x, i8 %a, i8 %b) {
 %c = icmp ult i16 %x, 0
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ule_16_1(i16 %x, i8 %a, i8 %b) {
 %c = icmp ule i16 %x, 0
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ucmp_8_16_2(i16 %x) {
 %r = call i8 @llvm.ucmp.i8.i16(i16 %x, i16 -2)
 ret i8 %r
}
define i16 @ucmp_16_16_2(i16 %x) {
 %r = call i16 @llvm.ucmp.i16.i16(i16 %x, i16 -2)
 ret i16 %r
}
define i16 @umax_16_2(i16 %x) {
 %r = call i16 @llvm.umax.i16(i16 %x, i16 -2)
 ret i16 %r
}
define i16 @umin_16_2(i16 %x) {
 %r = call i16 @llvm.umin.i16(i16 %x, i16 -2)
 ret i16 %r
}
define i16 @uadd.sat_16_2(i16 %x) {
 %r = call i16 @llvm.uadd.sat.i16(i16 %x, i16 -2)
 ret i16 %r
}
define i16 @usub.sat_16_2(i16 %x) {
 %r = call i16 @llvm.usub.sat.i16(i16 %x, i16 -2)
 ret i16 %r
}
define i8 @uaddo_16_2(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.uadd.with.overflow.i16(i16 %x, i16 -2)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @usubo_16_2(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.usub.with.overflow.i16(i16 %x, i16 -2)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @umulo_16_2(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.umul.with.overflow.i16(i16 %x, i16 -2)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ugt_16_2(i16 %x, i8 %a, i8 %b) {
 %c = icmp ugt i16 %x, -2
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @uge_16_2(i16 %x, i8 %a, i8 %b) {
 %c = icmp uge i16 %x, -2
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ult_16_2(i16 %x, i8 %a, i8 %b) {
 %c = icmp ult i16 %x, -2
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ule_16_2(i16 %x, i8 %a, i8 %b) {
 %c = icmp ule i16 %x, -2
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ucmp_8_16_3(i16 %x) {
 %r = call i8 @llvm.ucmp.i8.i16(i16 %x, i16 5)
 ret i8 %r
}
define i16 @ucmp_16_16_3(i16 %x) {
 %r = call i16 @llvm.ucmp.i16.i16(i16 %x, i16 5)
 ret i16 %r
}
define i16 @umax_16_3(i16 %x) {
 %r = call i16 @llvm.umax.i16(i16 %x, i16 5)
 ret i16 %r
}
define i16 @umin_16_3(i16 %x) {
 %r = call i16 @llvm.umin.i16(i16 %x, i16 5)
 ret i16 %r
}
define i16 @uadd.sat_16_3(i16 %x) {
 %r = call i16 @llvm.uadd.sat.i16(i16 %x, i16 5)
 ret i16 %r
}
define i16 @usub.sat_16_3(i16 %x) {
 %r = call i16 @llvm.usub.sat.i16(i16 %x, i16 5)
 ret i16 %r
}
define i8 @uaddo_16_3(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.uadd.with.overflow.i16(i16 %x, i16 5)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @usubo_16_3(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.usub.with.overflow.i16(i16 %x, i16 5)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @umulo_16_3(i16 %x, i8 %a, i8 %b) {
 %r = call {i16, i1} @llvm.umul.with.overflow.i16(i16 %x, i16 5)
 %c = extractvalue {i16, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ugt_16_3(i16 %x, i8 %a, i8 %b) {
 %c = icmp ugt i16 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @uge_16_3(i16 %x, i8 %a, i8 %b) {
 %c = icmp uge i16 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ult_16_3(i16 %x, i8 %a, i8 %b) {
 %c = icmp ult i16 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ule_16_3(i16 %x, i8 %a, i8 %b) {
 %c = icmp ule i16 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @scmp_8_32_0(i32 %x) {
 %r = call i8 @llvm.scmp.i8.i32(i32 %x, i32 2147483647)
 ret i8 %r
}
define i16 @scmp_16_32_0(i32 %x) {
 %r = call i16 @llvm.scmp.i16.i32(i32 %x, i32 2147483647)
 ret i16 %r
}
define i32 @smax_32_0(i32 %x) {
 %r = call i32 @llvm.smax.i32(i32 %x, i32 2147483647)
 ret i32 %r
}
define i32 @smin_32_0(i32 %x) {
 %r = call i32 @llvm.smin.i32(i32 %x, i32 2147483647)
 ret i32 %r
}
define i32 @sadd.sat_32_0(i32 %x) {
 %r = call i32 @llvm.sadd.sat.i32(i32 %x, i32 2147483647)
 ret i32 %r
}
define i32 @ssub.sat_32_0(i32 %x) {
 %r = call i32 @llvm.ssub.sat.i32(i32 %x, i32 2147483647)
 ret i32 %r
}
define i8 @saddo_32_0(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.sadd.with.overflow.i32(i32 %x, i32 2147483647)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ssubo_32_0(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.ssub.with.overflow.i32(i32 %x, i32 2147483647)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @smulo_32_0(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.smul.with.overflow.i32(i32 %x, i32 2147483647)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sgt_32_0(i32 %x, i8 %a, i8 %b) {
 %c = icmp sgt i32 %x, 2147483647
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sge_32_0(i32 %x, i8 %a, i8 %b) {
 %c = icmp sge i32 %x, 2147483647
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @slt_32_0(i32 %x, i8 %a, i8 %b) {
 %c = icmp slt i32 %x, 2147483647
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sle_32_0(i32 %x, i8 %a, i8 %b) {
 %c = icmp sle i32 %x, 2147483647
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @scmp_8_32_1(i32 %x) {
 %r = call i8 @llvm.scmp.i8.i32(i32 %x, i32 -2147483648)
 ret i8 %r
}
define i16 @scmp_16_32_1(i32 %x) {
 %r = call i16 @llvm.scmp.i16.i32(i32 %x, i32 -2147483648)
 ret i16 %r
}
define i32 @smax_32_1(i32 %x) {
 %r = call i32 @llvm.smax.i32(i32 %x, i32 -2147483648)
 ret i32 %r
}
define i32 @smin_32_1(i32 %x) {
 %r = call i32 @llvm.smin.i32(i32 %x, i32 -2147483648)
 ret i32 %r
}
define i32 @sadd.sat_32_1(i32 %x) {
 %r = call i32 @llvm.sadd.sat.i32(i32 %x, i32 -2147483648)
 ret i32 %r
}
define i32 @ssub.sat_32_1(i32 %x) {
 %r = call i32 @llvm.ssub.sat.i32(i32 %x, i32 -2147483648)
 ret i32 %r
}
define i8 @saddo_32_1(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.sadd.with.overflow.i32(i32 %x, i32 -2147483648)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ssubo_32_1(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.ssub.with.overflow.i32(i32 %x, i32 -2147483648)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @smulo_32_1(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.smul.with.overflow.i32(i32 %x, i32 -2147483648)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sgt_32_1(i32 %x, i8 %a, i8 %b) {
 %c = icmp sgt i32 %x, -2147483648
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sge_32_1(i32 %x, i8 %a, i8 %b) {
 %c = icmp sge i32 %x, -2147483648
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @slt_32_1(i32 %x, i8 %a, i8 %b) {
 %c = icmp slt i32 %x, -2147483648
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sle_32_1(i32 %x, i8 %a, i8 %b) {
 %c = icmp sle i32 %x, -2147483648
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @scmp_8_32_2(i32 %x) {
 %r = call i8 @llvm.scmp.i8.i32(i32 %x, i32 2147483646)
 ret i8 %r
}
define i16 @scmp_16_32_2(i32 %x) {
 %r = call i16 @llvm.scmp.i16.i32(i32 %x, i32 2147483646)
 ret i16 %r
}
define i32 @smax_32_2(i32 %x) {
 %r = call i32 @llvm.smax.i32(i32 %x, i32 2147483646)
 ret i32 %r
}
define i32 @smin_32_2(i32 %x) {
 %r = call i32 @llvm.smin.i32(i32 %x, i32 2147483646)
 ret i32 %r
}
define i32 @sadd.sat_32_2(i32 %x) {
 %r = call i32 @llvm.sadd.sat.i32(i32 %x, i32 2147483646)
 ret i32 %r
}
define i32 @ssub.sat_32_2(i32 %x) {
 %r = call i32 @llvm.ssub.sat.i32(i32 %x, i32 2147483646)
 ret i32 %r
}
define i8 @saddo_32_2(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.sadd.with.overflow.i32(i32 %x, i32 2147483646)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ssubo_32_2(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.ssub.with.overflow.i32(i32 %x, i32 2147483646)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @smulo_32_2(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.smul.with.overflow.i32(i32 %x, i32 2147483646)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sgt_32_2(i32 %x, i8 %a, i8 %b) {
 %c = icmp sgt i32 %x, 2147483646
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sge_32_2(i32 %x, i8 %a, i8 %b) {
 %c = icmp sge i32 %x, 2147483646
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @slt_32_2(i32 %x, i8 %a, i8 %b) {
 %c = icmp slt i32 %x, 2147483646
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sle_32_2(i32 %x, i8 %a, i8 %b) {
 %c = icmp sle i32 %x, 2147483646
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @scmp_8_32_3(i32 %x) {
 %r = call i8 @llvm.scmp.i8.i32(i32 %x, i32 5)
 ret i8 %r
}
define i16 @scmp_16_32_3(i32 %x) {
 %r = call i16 @llvm.scmp.i16.i32(i32 %x, i32 5)
 ret i16 %r
}
define i32 @smax_32_3(i32 %x) {
 %r = call i32 @llvm.smax.i32(i32 %x, i32 5)
 ret i32 %r
}
define i32 @smin_32_3(i32 %x) {
 %r = call i32 @llvm.smin.i32(i32 %x, i32 5)
 ret i32 %r
}
define i32 @sadd.sat_32_3(i32 %x) {
 %r = call i32 @llvm.sadd.sat.i32(i32 %x, i32 5)
 ret i32 %r
}
define i32 @ssub.sat_32_3(i32 %x) {
 %r = call i32 @llvm.ssub.sat.i32(i32 %x, i32 5)
 ret i32 %r
}
define i8 @saddo_32_3(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.sadd.with.overflow.i32(i32 %x, i32 5)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ssubo_32_3(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.ssub.with.overflow.i32(i32 %x, i32 5)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @smulo_32_3(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.smul.with.overflow.i32(i32 %x, i32 5)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sgt_32_3(i32 %x, i8 %a, i8 %b) {
 %c = icmp sgt i32 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sge_32_3(i32 %x, i8 %a, i8 %b) {
 %c = icmp sge i32 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @slt_32_3(i32 %x, i8 %a, i8 %b) {
 %c = icmp slt i32 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sle_32_3(i32 %x, i8 %a, i8 %b) {
 %c = icmp sle i32 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ucmp_8_32_0(i32 %x) {
 %r = call i8 @llvm.ucmp.i8.i32(i32 %x, i32 -1)
 ret i8 %r
}
define i16 @ucmp_16_32_0(i32 %x) {
 %r = call i16 @llvm.ucmp.i16.i32(i32 %x, i32 -1)
 ret i16 %r
}
define i32 @umax_32_0(i32 %x) {
 %r = call i32 @llvm.umax.i32(i32 %x, i32 -1)
 ret i32 %r
}
define i32 @umin_32_0(i32 %x) {
 %r = call i32 @llvm.umin.i32(i32 %x, i32 -1)
 ret i32 %r
}
define i32 @uadd.sat_32_0(i32 %x) {
 %r = call i32 @llvm.uadd.sat.i32(i32 %x, i32 -1)
 ret i32 %r
}
define i32 @usub.sat_32_0(i32 %x) {
 %r = call i32 @llvm.usub.sat.i32(i32 %x, i32 -1)
 ret i32 %r
}
define i8 @uaddo_32_0(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.uadd.with.overflow.i32(i32 %x, i32 -1)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @usubo_32_0(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.usub.with.overflow.i32(i32 %x, i32 -1)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @umulo_32_0(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.umul.with.overflow.i32(i32 %x, i32 -1)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ugt_32_0(i32 %x, i8 %a, i8 %b) {
 %c = icmp ugt i32 %x, -1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @uge_32_0(i32 %x, i8 %a, i8 %b) {
 %c = icmp uge i32 %x, -1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ult_32_0(i32 %x, i8 %a, i8 %b) {
 %c = icmp ult i32 %x, -1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ule_32_0(i32 %x, i8 %a, i8 %b) {
 %c = icmp ule i32 %x, -1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ucmp_8_32_1(i32 %x) {
 %r = call i8 @llvm.ucmp.i8.i32(i32 %x, i32 0)
 ret i8 %r
}
define i16 @ucmp_16_32_1(i32 %x) {
 %r = call i16 @llvm.ucmp.i16.i32(i32 %x, i32 0)
 ret i16 %r
}
define i32 @umax_32_1(i32 %x) {
 %r = call i32 @llvm.umax.i32(i32 %x, i32 0)
 ret i32 %r
}
define i32 @umin_32_1(i32 %x) {
 %r = call i32 @llvm.umin.i32(i32 %x, i32 0)
 ret i32 %r
}
define i32 @uadd.sat_32_1(i32 %x) {
 %r = call i32 @llvm.uadd.sat.i32(i32 %x, i32 0)
 ret i32 %r
}
define i32 @usub.sat_32_1(i32 %x) {
 %r = call i32 @llvm.usub.sat.i32(i32 %x, i32 0)
 ret i32 %r
}
define i8 @uaddo_32_1(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.uadd.with.overflow.i32(i32 %x, i32 0)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @usubo_32_1(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.usub.with.overflow.i32(i32 %x, i32 0)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @umulo_32_1(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.umul.with.overflow.i32(i32 %x, i32 0)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ugt_32_1(i32 %x, i8 %a, i8 %b) {
 %c = icmp ugt i32 %x, 0
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @uge_32_1(i32 %x, i8 %a, i8 %b) {
 %c = icmp uge i32 %x, 0
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ult_32_1(i32 %x, i8 %a, i8 %b) {
 %c = icmp ult i32 %x, 0
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ule_32_1(i32 %x, i8 %a, i8 %b) {
 %c = icmp ule i32 %x, 0
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ucmp_8_32_2(i32 %x) {
 %r = call i8 @llvm.ucmp.i8.i32(i32 %x, i32 -2)
 ret i8 %r
}
define i16 @ucmp_16_32_2(i32 %x) {
 %r = call i16 @llvm.ucmp.i16.i32(i32 %x, i32 -2)
 ret i16 %r
}
define i32 @umax_32_2(i32 %x) {
 %r = call i32 @llvm.umax.i32(i32 %x, i32 -2)
 ret i32 %r
}
define i32 @umin_32_2(i32 %x) {
 %r = call i32 @llvm.umin.i32(i32 %x, i32 -2)
 ret i32 %r
}
define i32 @uadd.sat_32_2(i32 %x) {
 %r = call i32 @llvm.uadd.sat.i32(i32 %x, i32 -2)
 ret i32 %r
}
define i32 @usub.sat_32_2(i32 %x) {
 %r = call i32 @llvm.usub.sat.i32(i32 %x, i32 -2)
 ret i32 %r
}
define i8 @uaddo_32_2(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.uadd.with.overflow.i32(i32 %x, i32 -2)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @usubo_32_2(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.usub.with.overflow.i32(i32 %x, i32 -2)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @umulo_32_2(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.umul.with.overflow.i32(i32 %x, i32 -2)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ugt_32_2(i32 %x, i8 %a, i8 %b) {
 %c = icmp ugt i32 %x, -2
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @uge_32_2(i32 %x, i8 %a, i8 %b) {
 %c = icmp uge i32 %x, -2
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ult_32_2(i32 %x, i8 %a, i8 %b) {
 %c = icmp ult i32 %x, -2
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ule_32_2(i32 %x, i8 %a, i8 %b) {
 %c = icmp ule i32 %x, -2
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ucmp_8_32_3(i32 %x) {
 %r = call i8 @llvm.ucmp.i8.i32(i32 %x, i32 5)
 ret i8 %r
}
define i16 @ucmp_16_32_3(i32 %x) {
 %r = call i16 @llvm.ucmp.i16.i32(i32 %x, i32 5)
 ret i16 %r
}
define i32 @umax_32_3(i32 %x) {
 %r = call i32 @llvm.umax.i32(i32 %x, i32 5)
 ret i32 %r
}
define i32 @umin_32_3(i32 %x) {
 %r = call i32 @llvm.umin.i32(i32 %x, i32 5)
 ret i32 %r
}
define i32 @uadd.sat_32_3(i32 %x) {
 %r = call i32 @llvm.uadd.sat.i32(i32 %x, i32 5)
 ret i32 %r
}
define i32 @usub.sat_32_3(i32 %x) {
 %r = call i32 @llvm.usub.sat.i32(i32 %x, i32 5)
 ret i32 %r
}
define i8 @uaddo_32_3(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.uadd.with.overflow.i32(i32 %x, i32 5)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @usubo_32_3(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.usub.with.overflow.i32(i32 %x, i32 5)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @umulo_32_3(i32 %x, i8 %a, i8 %b) {
 %r = call {i32, i1} @llvm.umul.with.overflow.i32(i32 %x, i32 5)
 %c = extractvalue {i32, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ugt_32_3(i32 %x, i8 %a, i8 %b) {
 %c = icmp ugt i32 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @uge_32_3(i32 %x, i8 %a, i8 %b) {
 %c = icmp uge i32 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ult_32_3(i32 %x, i8 %a, i8 %b) {
 %c = icmp ult i32 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ule_32_3(i32 %x, i8 %a, i8 %b) {
 %c = icmp ule i32 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @scmp_8_64_0(i64 %x) {
 %r = call i8 @llvm.scmp.i8.i64(i64 %x, i64 9223372036854775807)
 ret i8 %r
}
define i16 @scmp_16_64_0(i64 %x) {
 %r = call i16 @llvm.scmp.i16.i64(i64 %x, i64 9223372036854775807)
 ret i16 %r
}
define i64 @smax_64_0(i64 %x) {
 %r = call i64 @llvm.smax.i64(i64 %x, i64 9223372036854775807)
 ret i64 %r
}
define i64 @smin_64_0(i64 %x) {
 %r = call i64 @llvm.smin.i64(i64 %x, i64 9223372036854775807)
 ret i64 %r
}
define i64 @sadd.sat_64_0(i64 %x) {
 %r = call i64 @llvm.sadd.sat.i64(i64 %x, i64 9223372036854775807)
 ret i64 %r
}
define i64 @ssub.sat_64_0(i64 %x) {
 %r = call i64 @llvm.ssub.sat.i64(i64 %x, i64 9223372036854775807)
 ret i64 %r
}
define i8 @saddo_64_0(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.sadd.with.overflow.i64(i64 %x, i64 9223372036854775807)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ssubo_64_0(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.ssub.with.overflow.i64(i64 %x, i64 9223372036854775807)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @smulo_64_0(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.smul.with.overflow.i64(i64 %x, i64 9223372036854775807)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sgt_64_0(i64 %x, i8 %a, i8 %b) {
 %c = icmp sgt i64 %x, 9223372036854775807
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sge_64_0(i64 %x, i8 %a, i8 %b) {
 %c = icmp sge i64 %x, 9223372036854775807
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @slt_64_0(i64 %x, i8 %a, i8 %b) {
 %c = icmp slt i64 %x, 9223372036854775807
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sle_64_0(i64 %x, i8 %a, i8 %b) {
 %c = icmp sle i64 %x, 9223372036854775807
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @scmp_8_64_1(i64 %x) {
 %r = call i8 @llvm.scmp.i8.i64(i64 %x, i64 -9223372036854775808)
 ret i8 %r
}
define i16 @scmp_16_64_1(i64 %x) {
 %r = call i16 @llvm.scmp.i16.i64(i64 %x, i64 -9223372036854775808)
 ret i16 %r
}
define i64 @smax_64_1(i64 %x) {
 %r = call i64 @llvm.smax.i64(i64 %x, i64 -9223372036854775808)
 ret i64 %r
}
define i64 @smin_64_1(i64 %x) {
 %r = call i64 @llvm.smin.i64(i64 %x, i64 -9223372036854775808)
 ret i64 %r
}
define i64 @sadd.sat_64_1(i64 %x) {
 %r = call i64 @llvm.sadd.sat.i64(i64 %x, i64 -9223372036854775808)
 ret i64 %r
}
define i64 @ssub.sat_64_1(i64 %x) {
 %r = call i64 @llvm.ssub.sat.i64(i64 %x, i64 -9223372036854775808)
 ret i64 %r
}
define i8 @saddo_64_1(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.sadd.with.overflow.i64(i64 %x, i64 -9223372036854775808)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ssubo_64_1(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.ssub.with.overflow.i64(i64 %x, i64 -9223372036854775808)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @smulo_64_1(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.smul.with.overflow.i64(i64 %x, i64 -9223372036854775808)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sgt_64_1(i64 %x, i8 %a, i8 %b) {
 %c = icmp sgt i64 %x, -9223372036854775808
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sge_64_1(i64 %x, i8 %a, i8 %b) {
 %c = icmp sge i64 %x, -9223372036854775808
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @slt_64_1(i64 %x, i8 %a, i8 %b) {
 %c = icmp slt i64 %x, -9223372036854775808
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sle_64_1(i64 %x, i8 %a, i8 %b) {
 %c = icmp sle i64 %x, -9223372036854775808
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @scmp_8_64_2(i64 %x) {
 %r = call i8 @llvm.scmp.i8.i64(i64 %x, i64 9223372036854775806)
 ret i8 %r
}
define i16 @scmp_16_64_2(i64 %x) {
 %r = call i16 @llvm.scmp.i16.i64(i64 %x, i64 9223372036854775806)
 ret i16 %r
}
define i64 @smax_64_2(i64 %x) {
 %r = call i64 @llvm.smax.i64(i64 %x, i64 9223372036854775806)
 ret i64 %r
}
define i64 @smin_64_2(i64 %x) {
 %r = call i64 @llvm.smin.i64(i64 %x, i64 9223372036854775806)
 ret i64 %r
}
define i64 @sadd.sat_64_2(i64 %x) {
 %r = call i64 @llvm.sadd.sat.i64(i64 %x, i64 9223372036854775806)
 ret i64 %r
}
define i64 @ssub.sat_64_2(i64 %x) {
 %r = call i64 @llvm.ssub.sat.i64(i64 %x, i64 9223372036854775806)
 ret i64 %r
}
define i8 @saddo_64_2(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.sadd.with.overflow.i64(i64 %x, i64 9223372036854775806)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ssubo_64_2(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.ssub.with.overflow.i64(i64 %x, i64 9223372036854775806)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @smulo_64_2(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.smul.with.overflow.i64(i64 %x, i64 9223372036854775806)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sgt_64_2(i64 %x, i8 %a, i8 %b) {
 %c = icmp sgt i64 %x, 9223372036854775806
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sge_64_2(i64 %x, i8 %a, i8 %b) {
 %c = icmp sge i64 %x, 9223372036854775806
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @slt_64_2(i64 %x, i8 %a, i8 %b) {
 %c = icmp slt i64 %x, 9223372036854775806
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sle_64_2(i64 %x, i8 %a, i8 %b) {
 %c = icmp sle i64 %x, 9223372036854775806
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @scmp_8_64_3(i64 %x) {
 %r = call i8 @llvm.scmp.i8.i64(i64 %x, i64 9223372032559808512)
 ret i8 %r
}
define i16 @scmp_16_64_3(i64 %x) {
 %r = call i16 @llvm.scmp.i16.i64(i64 %x, i64 9223372032559808512)
 ret i16 %r
}
define i64 @smax_64_3(i64 %x) {
 %r = call i64 @llvm.smax.i64(i64 %x, i64 9223372032559808512)
 ret i64 %r
}
define i64 @smin_64_3(i64 %x) {
 %r = call i64 @llvm.smin.i64(i64 %x, i64 9223372032559808512)
 ret i64 %r
}
define i64 @sadd.sat_64_3(i64 %x) {
 %r = call i64 @llvm.sadd.sat.i64(i64 %x, i64 9223372032559808512)
 ret i64 %r
}
define i64 @ssub.sat_64_3(i64 %x) {
 %r = call i64 @llvm.ssub.sat.i64(i64 %x, i64 9223372032559808512)
 ret i64 %r
}
define i8 @saddo_64_3(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.sadd.with.overflow.i64(i64 %x, i64 9223372032559808512)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ssubo_64_3(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.ssub.with.overflow.i64(i64 %x, i64 9223372032559808512)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @smulo_64_3(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.smul.with.overflow.i64(i64 %x, i64 9223372032559808512)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sgt_64_3(i64 %x, i8 %a, i8 %b) {
 %c = icmp sgt i64 %x, 9223372032559808512
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sge_64_3(i64 %x, i8 %a, i8 %b) {
 %c = icmp sge i64 %x, 9223372032559808512
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @slt_64_3(i64 %x, i8 %a, i8 %b) {
 %c = icmp slt i64 %x, 9223372032559808512
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sle_64_3(i64 %x, i8 %a, i8 %b) {
 %c = icmp sle i64 %x, 9223372032559808512
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @scmp_8_64_4(i64 %x) {
 %r = call i8 @llvm.scmp.i8.i64(i64 %x, i64 5)
 ret i8 %r
}
define i16 @scmp_16_64_4(i64 %x) {
 %r = call i16 @llvm.scmp.i16.i64(i64 %x, i64 5)
 ret i16 %r
}
define i64 @smax_64_4(i64 %x) {
 %r = call i64 @llvm.smax.i64(i64 %x, i64 5)
 ret i64 %r
}
define i64 @smin_64_4(i64 %x) {
 %r = call i64 @llvm.smin.i64(i64 %x, i64 5)
 ret i64 %r
}
define i64 @sadd.sat_64_4(i64 %x) {
 %r = call i64 @llvm.sadd.sat.i64(i64 %x, i64 5)
 ret i64 %r
}
define i64 @ssub.sat_64_4(i64 %x) {
 %r = call i64 @llvm.ssub.sat.i64(i64 %x, i64 5)
 ret i64 %r
}
define i8 @saddo_64_4(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.sadd.with.overflow.i64(i64 %x, i64 5)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ssubo_64_4(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.ssub.with.overflow.i64(i64 %x, i64 5)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @smulo_64_4(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.smul.with.overflow.i64(i64 %x, i64 5)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sgt_64_4(i64 %x, i8 %a, i8 %b) {
 %c = icmp sgt i64 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sge_64_4(i64 %x, i8 %a, i8 %b) {
 %c = icmp sge i64 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @slt_64_4(i64 %x, i8 %a, i8 %b) {
 %c = icmp slt i64 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @sle_64_4(i64 %x, i8 %a, i8 %b) {
 %c = icmp sle i64 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ucmp_8_64_0(i64 %x) {
 %r = call i8 @llvm.ucmp.i8.i64(i64 %x, i64 -1)
 ret i8 %r
}
define i16 @ucmp_16_64_0(i64 %x) {
 %r = call i16 @llvm.ucmp.i16.i64(i64 %x, i64 -1)
 ret i16 %r
}
define i64 @umax_64_0(i64 %x) {
 %r = call i64 @llvm.umax.i64(i64 %x, i64 -1)
 ret i64 %r
}
define i64 @umin_64_0(i64 %x) {
 %r = call i64 @llvm.umin.i64(i64 %x, i64 -1)
 ret i64 %r
}
define i64 @uadd.sat_64_0(i64 %x) {
 %r = call i64 @llvm.uadd.sat.i64(i64 %x, i64 -1)
 ret i64 %r
}
define i64 @usub.sat_64_0(i64 %x) {
 %r = call i64 @llvm.usub.sat.i64(i64 %x, i64 -1)
 ret i64 %r
}
define i8 @uaddo_64_0(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.uadd.with.overflow.i64(i64 %x, i64 -1)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @usubo_64_0(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.usub.with.overflow.i64(i64 %x, i64 -1)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @umulo_64_0(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.umul.with.overflow.i64(i64 %x, i64 -1)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ugt_64_0(i64 %x, i8 %a, i8 %b) {
 %c = icmp ugt i64 %x, -1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @uge_64_0(i64 %x, i8 %a, i8 %b) {
 %c = icmp uge i64 %x, -1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ult_64_0(i64 %x, i8 %a, i8 %b) {
 %c = icmp ult i64 %x, -1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ule_64_0(i64 %x, i8 %a, i8 %b) {
 %c = icmp ule i64 %x, -1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ucmp_8_64_1(i64 %x) {
 %r = call i8 @llvm.ucmp.i8.i64(i64 %x, i64 0)
 ret i8 %r
}
define i16 @ucmp_16_64_1(i64 %x) {
 %r = call i16 @llvm.ucmp.i16.i64(i64 %x, i64 0)
 ret i16 %r
}
define i64 @umax_64_1(i64 %x) {
 %r = call i64 @llvm.umax.i64(i64 %x, i64 0)
 ret i64 %r
}
define i64 @umin_64_1(i64 %x) {
 %r = call i64 @llvm.umin.i64(i64 %x, i64 0)
 ret i64 %r
}
define i64 @uadd.sat_64_1(i64 %x) {
 %r = call i64 @llvm.uadd.sat.i64(i64 %x, i64 0)
 ret i64 %r
}
define i64 @usub.sat_64_1(i64 %x) {
 %r = call i64 @llvm.usub.sat.i64(i64 %x, i64 0)
 ret i64 %r
}
define i8 @uaddo_64_1(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.uadd.with.overflow.i64(i64 %x, i64 0)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @usubo_64_1(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.usub.with.overflow.i64(i64 %x, i64 0)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @umulo_64_1(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.umul.with.overflow.i64(i64 %x, i64 0)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ugt_64_1(i64 %x, i8 %a, i8 %b) {
 %c = icmp ugt i64 %x, 0
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @uge_64_1(i64 %x, i8 %a, i8 %b) {
 %c = icmp uge i64 %x, 0
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ult_64_1(i64 %x, i8 %a, i8 %b) {
 %c = icmp ult i64 %x, 0
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ule_64_1(i64 %x, i8 %a, i8 %b) {
 %c = icmp ule i64 %x, 0
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ucmp_8_64_2(i64 %x) {
 %r = call i8 @llvm.ucmp.i8.i64(i64 %x, i64 -2)
 ret i8 %r
}
define i16 @ucmp_16_64_2(i64 %x) {
 %r = call i16 @llvm.ucmp.i16.i64(i64 %x, i64 -2)
 ret i16 %r
}
define i64 @umax_64_2(i64 %x) {
 %r = call i64 @llvm.umax.i64(i64 %x, i64 -2)
 ret i64 %r
}
define i64 @umin_64_2(i64 %x) {
 %r = call i64 @llvm.umin.i64(i64 %x, i64 -2)
 ret i64 %r
}
define i64 @uadd.sat_64_2(i64 %x) {
 %r = call i64 @llvm.uadd.sat.i64(i64 %x, i64 -2)
 ret i64 %r
}
define i64 @usub.sat_64_2(i64 %x) {
 %r = call i64 @llvm.usub.sat.i64(i64 %x, i64 -2)
 ret i64 %r
}
define i8 @uaddo_64_2(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.uadd.with.overflow.i64(i64 %x, i64 -2)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @usubo_64_2(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.usub.with.overflow.i64(i64 %x, i64 -2)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @umulo_64_2(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.umul.with.overflow.i64(i64 %x, i64 -2)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ugt_64_2(i64 %x, i8 %a, i8 %b) {
 %c = icmp ugt i64 %x, -2
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @uge_64_2(i64 %x, i8 %a, i8 %b) {
 %c = icmp uge i64 %x, -2
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ult_64_2(i64 %x, i8 %a, i8 %b) {
 %c = icmp ult i64 %x, -2
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ule_64_2(i64 %x, i8 %a, i8 %b) {
 %c = icmp ule i64 %x, -2
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ucmp_8_64_3(i64 %x) {
 %r = call i8 @llvm.ucmp.i8.i64(i64 %x, i64 -4294967296)
 ret i8 %r
}
define i16 @ucmp_16_64_3(i64 %x) {
 %r = call i16 @llvm.ucmp.i16.i64(i64 %x, i64 -4294967296)
 ret i16 %r
}
define i64 @umax_64_3(i64 %x) {
 %r = call i64 @llvm.umax.i64(i64 %x, i64 -4294967296)
 ret i64 %r
}
define i64 @umin_64_3(i64 %x) {
 %r = call i64 @llvm.umin.i64(i64 %x, i64 -4294967296)
 ret i64 %r
}
define i64 @uadd.sat_64_3(i64 %x) {
 %r = call i64 @llvm.uadd.sat.i64(i64 %x, i64 -4294967296)
 ret i64 %r
}
define i64 @usub.sat_64_3(i64 %x) {
 %r = call i64 @llvm.usub.sat.i64(i64 %x, i64 -4294967296)
 ret i64 %r
}
define i8 @uaddo_64_3(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.uadd.with.overflow.i64(i64 %x, i64 -4294967296)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @usubo_64_3(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.usub.with.overflow.i64(i64 %x, i64 -4294967296)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @umulo_64_3(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.umul.with.overflow.i64(i64 %x, i64 -4294967296)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ugt_64_3(i64 %x, i8 %a, i8 %b) {
 %c = icmp ugt i64 %x, -4294967296
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @uge_64_3(i64 %x, i8 %a, i8 %b) {
 %c = icmp uge i64 %x, -4294967296
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ult_64_3(i64 %x, i8 %a, i8 %b) {
 %c = icmp ult i64 %x, -4294967296
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ule_64_3(i64 %x, i8 %a, i8 %b) {
 %c = icmp ule i64 %x, -4294967296
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ucmp_8_64_4(i64 %x) {
 %r = call i8 @llvm.ucmp.i8.i64(i64 %x, i64 5)
 ret i8 %r
}
define i16 @ucmp_16_64_4(i64 %x) {
 %r = call i16 @llvm.ucmp.i16.i64(i64 %x, i64 5)
 ret i16 %r
}
define i64 @umax_64_4(i64 %x) {
 %r = call i64 @llvm.umax.i64(i64 %x, i64 5)
 ret i64 %r
}
define i64 @umin_64_4(i64 %x) {
 %r = call i64 @llvm.umin.i64(i64 %x, i64 5)
 ret i64 %r
}
define i64 @uadd.sat_64_4(i64 %x) {
 %r = call i64 @llvm.uadd.sat.i64(i64 %x, i64 5)
 ret i64 %r
}
define i64 @usub.sat_64_4(i64 %x) {
 %r = call i64 @llvm.usub.sat.i64(i64 %x, i64 5)
 ret i64 %r
}
define i8 @uaddo_64_4(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.uadd.with.overflow.i64(i64 %x, i64 5)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @usubo_64_4(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.usub.with.overflow.i64(i64 %x, i64 5)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @umulo_64_4(i64 %x, i8 %a, i8 %b) {
 %r = call {i64, i1} @llvm.umul.with.overflow.i64(i64 %x, i64 5)
 %c = extractvalue {i64, i1} %r, 1
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ugt_64_4(i64 %x, i8 %a, i8 %b) {
 %c = icmp ugt i64 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @uge_64_4(i64 %x, i8 %a, i8 %b) {
 %c = icmp uge i64 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ult_64_4(i64 %x, i8 %a, i8 %b) {
 %c = icmp ult i64 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
define i8 @ule_64_4(i64 %x, i8 %a, i8 %b) {
 %c = icmp ule i64 %x, 5
 %s = select i1 %c, i8 %a, i8 %b
 ret i8 %s
}
declare i8 @llvm.scmp.i8.i8(i8, i8)
declare i16 @llvm.scmp.i16.i8(i8, i8)
declare i8 @llvm.smax.i8(i8, i8)
declare i8 @llvm.smin.i8(i8, i8)
declare i8 @llvm.sadd.sat.i8(i8, i8)
declare i8 @llvm.ssub.sat.i8(i8, i8)
declare {i8, i1} @llvm.sadd.with.overflow.i8(i8, i8)
declare {i8, i1} @llvm.ssub.with.overflow.i8(i8, i8)
declare {i8, i1} @llvm.smul.with.overflow.i8(i8, i8)
declare i8 @llvm.ucmp.i8.i8(i8, i8)
declare i16 @llvm.ucmp.i16.i8(i8, i8)
declare i8 @llvm.umax.i8(i8, i8)
declare i8 @llvm.umin.i8(i8, i8)
declare i8 @llvm.uadd.sat.i8(i8, i8)
declare i8 @llvm.usub.sat.i8(i8, i8)
declare {i8, i1} @llvm.uadd.with.overflow.i8(i8, i8)
declare {i8, i1} @llvm.usub.with.overflow.i8(i8, i8)
declare {i8, i1} @llvm.umul.with.overflow.i8(i8, i8)
declare i8 @llvm.scmp.i8.i16(i16, i16)
declare i16 @llvm.scmp.i16.i16(i16, i16)
declare i16 @llvm.smax.i16(i16, i16)
declare i16 @llvm.smin.i16(i16, i16)
declare i16 @llvm.sadd.sat.i16(i16, i16)
declare i16 @llvm.ssub.sat.i16(i16, i16)
declare {i16, i1} @llvm.sadd.with.overflow.i16(i16, i16)
declare {i16, i1} @llvm.ssub.with.overflow.i16(i16, i16)
declare {i16, i1} @llvm.smul.with.overflow.i16(i16, i16)
declare i8 @llvm.ucmp.i8.i16(i16, i16)
declare i16 @llvm.ucmp.i16.i16(i16, i16)
declare i16 @llvm.umax.i16(i16, i16)
declare i16 @llvm.umin.i16(i16, i16)
declare i16 @llvm.uadd.sat.i16(i16, i16)
declare i16 @llvm.usub.sat.i16(i16, i16)
declare {i16, i1} @llvm.uadd.with.overflow.i16(i16, i16)
declare {i16, i1} @llvm.usub.with.overflow.i16(i16, i16)
declare {i16, i1} @llvm.umul.with.overflow.i16(i16, i16)
declare i8 @llvm.scmp.i8.i32(i32, i32)
declare i16 @llvm.scmp.i16.i32(i32, i32)
declare i32 @llvm.smax.i32(i32, i32)
declare i32 @llvm.smin.i32(i32, i32)
declare i32 @llvm.sadd.sat.i32(i32, i32)
declare i32 @llvm.ssub.sat.i32(i32, i32)
declare {i32, i1} @llvm.sadd.with.overflow.i32(i32, i32)
declare {i32, i1} @llvm.ssub.with.overflow.i32(i32, i32)
declare {i32, i1} @llvm.smul.with.overflow.i32(i32, i32)
declare i8 @llvm.ucmp.i8.i32(i32, i32)
declare i16 @llvm.ucmp.i16.i32(i32, i32)
declare i32 @llvm.umax.i32(i32, i32)
declare i32 @llvm.umin.i32(i32, i32)
declare i32 @llvm.uadd.sat.i32(i32, i32)
declare i32 @llvm.usub.sat.i32(i32, i32)
declare {i32, i1} @llvm.uadd.with.overflow.i32(i32, i32)
declare {i32, i1} @llvm.usub.with.overflow.i32(i32, i32)
declare {i32, i1} @llvm.umul.with.overflow.i32(i32, i32)
declare i8 @llvm.scmp.i8.i64(i64, i64)
declare i16 @llvm.scmp.i16.i64(i64, i64)
declare i64 @llvm.smax.i64(i64, i64)
declare i64 @llvm.smin.i64(i64, i64)
declare i64 @llvm.sadd.sat.i64(i64, i64)
declare i64 @llvm.ssub.sat.i64(i64, i64)
declare {i64, i1} @llvm.sadd.with.overflow.i64(i64, i64)
declare {i64, i1} @llvm.ssub.with.overflow.i64(i64, i64)
declare {i64, i1} @llvm.smul.with.overflow.i64(i64, i64)
declare i8 @llvm.ucmp.i8.i64(i64, i64)
declare i16 @llvm.ucmp.i16.i64(i64, i64)
declare i64 @llvm.umax.i64(i64, i64)
declare i64 @llvm.umin.i64(i64, i64)
declare i64 @llvm.uadd.sat.i64(i64, i64)
declare i64 @llvm.usub.sat.i64(i64, i64)
declare {i64, i1} @llvm.uadd.with.overflow.i64(i64, i64)
declare {i64, i1} @llvm.usub.with.overflow.i64(i64, i64)
declare {i64, i1} @llvm.umul.with.overflow.i64(i64, i64)
