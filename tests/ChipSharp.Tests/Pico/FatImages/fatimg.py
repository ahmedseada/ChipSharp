#!/usr/bin/env python3
"""fatimg.py - build and check helpers for FAT12/FAT16/FAT32 test images.

Independent of mtools/dosfstools: it parses the MBR, BPB, FSInfo, FAT and
directories itself (stdlib only).  The 'manifest' and 'pyfat' commands also use
pyfatfs, so run those with the pyfatfs venv:

    D:/Tools/pyfatfs/Scripts/python.exe -I fatimg.py <command> ...

Commands (all sizes in bytes, LBAs in 512-byte sectors):
  info IMG [--json]            BPB/FSInfo/MBR summary, cluster count, FAT type, free clusters
  walk IMG [--json]            raw directory tree: 8.3 name, LFN, attr, NTRes, first cluster, size, chain runs
  verify IMG                   own structural check (independent of fsck.fat): FAT copies, FAT[0]/[1]
                               dirty bit, FSInfo, backup boot sector, chains vs sizes, cross-links,
                               lost clusters, '.'/'..', 8.3 name bytes, LFN checksums; exit 1 on errors
  cat IMG PATH                 write a file's bytes to stdout (raw parser)
  extract IMG OUTDIR           extract the whole tree with the raw parser
  part IMG OUT                 copy the FAT volume (partition) out of an MBR image, e.g. for fsck.fat
  fsck IMG [--fsck EXE]        run fsck.fat -n -v on the volume (handles MBR offset); exit 0 if clean
  compare IMG DIR              exact tree comparison image vs host directory (names, sizes, bytes)
  content DIR CLUSTER_BYTES    write the standard test file set into DIR
  gen FILE SIZE [--seed S]     write SIZE bytes, byte i = (i + S) % 251
  mbr IMG TOTAL START COUNT TYPE  create IMG of TOTAL bytes (zeros) with an MBR holding one partition
  fsinfo IMG [--free N|unknown|actual] [--next N|unknown] [--lead-sig N]  patch the primary FSInfo
  ntres IMG PATH VALUE         patch the NTRes (case) byte of a directory entry
  badbpb IMG                   corrupt the BPB of the volume (BytsPerSec=0, SecPerClus=0), keep 0x55AA
  manifest OUT.json IMGDIR CONTENTROOT [--sevenzip EXE] [--fsck EXE]
                               read every image with pyfatfs + 7-Zip + this parser, compare with
                               CONTENTROOT/<image-stem>/, run fsck.fat, write the manifest
  pyfat IMG                    list the tree with pyfatfs only (needs the venv)
"""
import argparse
import hashlib
import json
import mmap
import os
import shutil
import struct
import subprocess
import sys
import tempfile

SECTOR = 512
FAT_PART_TYPES = {0x01: "FAT12", 0x04: "FAT16 <32MiB", 0x06: "FAT16", 0x0B: "FAT32 CHS",
                  0x0C: "FAT32 LBA", 0x0E: "FAT16 LBA"}

DEFAULT_FSCK = r"D:\Tools\dosfstools\usr\bin\fsck.fat.exe"
DEFAULT_7Z = r"D:\Tools\7zip\7z.exe"


def u16(b, o):
    return struct.unpack_from("<H", b, o)[0]


def u32(b, o):
    return struct.unpack_from("<I", b, o)[0]


def sha256(data):
    return hashlib.sha256(data).hexdigest()


class FatError(Exception):
    pass


# --------------------------------------------------------------------------- layout

def looks_like_vbr(s):
    """Heuristic BPB validity check (the same checks a driver should make)."""
    if len(s) < 512 or s[510:512] != b"\x55\xAA":
        return False
    if not ((s[0] == 0xEB and s[2] == 0x90) or s[0] == 0xE9):
        return False
    bps, spc, rsvd, nfats = u16(s, 11), s[13], u16(s, 14), s[16]
    if bps not in (512, 1024, 2048, 4096):
        return False
    if spc == 0 or spc & (spc - 1):
        return False
    if rsvd == 0 or nfats == 0:
        return False
    if u16(s, 19) == 0 and u32(s, 32) == 0:
        return False
    if u16(s, 22) == 0 and u32(s, 36) == 0:
        return False
    if s[21] != 0xF0 and s[21] < 0xF8:
        return False
    return True


def parse_mbr(s):
    parts = []
    for i in range(4):
        e = s[446 + 16 * i: 446 + 16 * (i + 1)]
        ptype = e[4]
        if ptype == 0:
            continue
        parts.append({"index": i, "status": e[0], "type": ptype,
                      "type_name": FAT_PART_TYPES.get(ptype, "other"),
                      "start_lba": u32(e, 8), "sectors": u32(e, 12)})
    return {"disk_signature": "%08X" % u32(s, 440), "partitions": parts}


def locate_volume(img):
    """Return (byte_offset, mbr_info_or_None). Raises FatError if no FAT volume is found."""
    s0 = img[:SECTOR]
    if len(s0) < SECTOR:
        raise FatError("image shorter than one sector")
    if s0[510:512] != b"\x55\xAA":
        raise FatError("sector 0 has no 0x55AA signature (blank or not FAT)")
    if looks_like_vbr(s0):
        return 0, None
    mbr = parse_mbr(s0)
    for p in mbr["partitions"]:
        if p["type"] in FAT_PART_TYPES and p["start_lba"] > 0:
            off = p["start_lba"] * SECTOR
            if looks_like_vbr(img[off:off + SECTOR]):
                mbr["used_partition"] = p["index"]
                return off, mbr
            raise FatError("MBR partition %d (type 0x%02X) at LBA %d has no valid BPB"
                           % (p["index"], p["type"], p["start_lba"]))
    raise FatError("sector 0 is neither a FAT boot sector nor an MBR with a FAT partition")


def parse_bpb(s):
    d = {"OEMName": s[3:11].decode("latin1"), "BytsPerSec": u16(s, 11), "SecPerClus": s[13],
         "RsvdSecCnt": u16(s, 14), "NumFATs": s[16], "RootEntCnt": u16(s, 17),
         "TotSec16": u16(s, 19), "Media": s[21], "FATSz16": u16(s, 22), "SecPerTrk": u16(s, 24),
         "NumHeads": u16(s, 26), "HiddSec": u32(s, 28), "TotSec32": u32(s, 32)}
    if d["FATSz16"] == 0:
        d.update({"FATSz32": u32(s, 36), "ExtFlags": u16(s, 40), "FSVer": u16(s, 42),
                  "RootClus": u32(s, 44), "FSInfo": u16(s, 48), "BkBootSec": u16(s, 50)})
        ebpb = 64
    else:
        ebpb = 36
    d.update({"DrvNum": s[ebpb], "BootSig": s[ebpb + 2]})
    if d["BootSig"] == 0x29:
        d.update({"VolID": "%08X" % u32(s, ebpb + 3),
                  "VolLab": s[ebpb + 7:ebpb + 18].decode("latin1"),
                  "FilSysType": s[ebpb + 18:ebpb + 26].decode("latin1")})
    d["TotSec"] = d["TotSec16"] or d["TotSec32"]
    d["FATSz"] = d["FATSz16"] or d.get("FATSz32", 0)
    d["RootDirSectors"] = (d["RootEntCnt"] * 32 + d["BytsPerSec"] - 1) // d["BytsPerSec"]
    d["FirstDataSector"] = d["RsvdSecCnt"] + d["NumFATs"] * d["FATSz"] + d["RootDirSectors"]
    d["DataSec"] = d["TotSec"] - d["FirstDataSector"]
    d["CountofClusters"] = d["DataSec"] // d["SecPerClus"]
    n = d["CountofClusters"]
    d["FATType"] = "FAT12" if n < 4085 else ("FAT16" if n < 65525 else "FAT32")
    return d


# --------------------------------------------------------------------------- volume

def lfn_checksum(name11):
    s = 0
    for c in name11:
        s = (((s & 1) << 7) + (s >> 1) + c) & 0xFF
    return s


def runs(chain):
    out = []
    for c in chain:
        if out and out[-1][0] + out[-1][1] == c:
            out[-1][1] += 1
        else:
            out.append([c, 1])
    return out


class Volume:
    def __init__(self, path):
        # memory-mapped, so multi-GB SD card dumps work too
        self._f = open(path, "rb")
        size = os.fstat(self._f.fileno()).st_size
        self.img = mmap.mmap(self._f.fileno(), 0, access=mmap.ACCESS_READ) if size else b""
        self.path = path
        self.base, self.mbr = locate_volume(self.img)
        self.bpb = b = parse_bpb(self.img[self.base:self.base + SECTOR])
        self.type = b["FATType"]
        self.bps = b["BytsPerSec"]
        self.cluster_size = b["BytsPerSec"] * b["SecPerClus"]
        self.max_cluster = b["CountofClusters"] + 1
        if self.type == "FAT32" and b["FATSz16"] != 0:
            raise FatError("cluster count says FAT32 but FATSz16 != 0")
        if self.type != "FAT32" and b["FATSz16"] == 0:
            raise FatError("cluster count says %s but FATSz16 == 0 (FAT32-style BPB)" % self.type)
        active = 0
        if self.type == "FAT32" and b["ExtFlags"] & 0x80:
            active = b["ExtFlags"] & 0x0F
        self.fat_off = self.base + (b["RsvdSecCnt"] + active * b["FATSz"]) * self.bps
        self.root_off = self.base + (b["RsvdSecCnt"] + b["NumFATs"] * b["FATSz"]) * self.bps
        self.data_off = self.base + b["FirstDataSector"] * self.bps
        end = self.base + b["TotSec"] * self.bps
        if end > len(self.img):
            raise FatError("volume (%d sectors) extends past end of image" % b["TotSec"])
        self.warnings = []

    def close(self):
        if isinstance(self.img, mmap.mmap):
            self.img.close()
        self._f.close()

    # FAT access
    def fat(self, n):
        if self.type == "FAT16":
            return u16(self.img, self.fat_off + 2 * n)
        if self.type == "FAT32":
            return u32(self.img, self.fat_off + 4 * n) & 0x0FFFFFFF
        o = self.fat_off + n + n // 2
        v = u16(self.img, o)
        return (v >> 4) if n & 1 else (v & 0xFFF)

    def is_eoc(self, v):
        return v >= {"FAT12": 0xFF8, "FAT16": 0xFFF8, "FAT32": 0x0FFFFFF8}[self.type]

    def chain(self, first):
        out, seen, c = [], set(), first
        while True:
            if c < 2 or c > self.max_cluster:
                raise FatError("cluster %d out of range in chain starting at %d" % (c, first))
            if c in seen:
                raise FatError("loop in chain starting at %d" % first)
            seen.add(c)
            out.append(c)
            v = self.fat(c)
            if self.is_eoc(v):
                return out
            if v == 0:
                raise FatError("chain from %d hits free cluster at %d" % (first, c))
            if v == {"FAT12": 0xFF7, "FAT16": 0xFFF7, "FAT32": 0x0FFFFFF7}[self.type]:
                raise FatError("chain from %d hits bad-cluster mark at %d" % (first, c))
            c = v

    def cluster(self, n):
        o = self.data_off + (n - 2) * self.cluster_size
        return self.img[o:o + self.cluster_size]

    def free_clusters(self):
        return sum(1 for n in range(2, self.max_cluster + 1) if self.fat(n) == 0)

    def fsinfo(self):
        if self.type != "FAT32":
            return None
        o = self.base + self.bpb["FSInfo"] * self.bps
        s = self.img[o:o + 512]
        return {"sector": self.bpb["FSInfo"], "LeadSig": "%08X" % u32(s, 0),
                "StrucSig": "%08X" % u32(s, 484), "TrailSig": "%08X" % u32(s, 508),
                "valid_signatures": u32(s, 0) == 0x41615252 and u32(s, 484) == 0x61417272
                and u32(s, 508) == 0xAA550000,
                "Free_Count": u32(s, 488), "Nxt_Free": u32(s, 492)}

    # directories
    def dir_bytes(self, first_cluster):
        """first_cluster None/0 = root directory."""
        if not first_cluster:
            if self.type == "FAT32":
                ch = self.chain(self.bpb["RootClus"])
                return b"".join(self.cluster(c) for c in ch), ch
            n = self.bpb["RootEntCnt"] * 32
            return self.img[self.root_off:self.root_off + n], None
        ch = self.chain(first_cluster)
        return b"".join(self.cluster(c) for c in ch), ch

    def read_dir(self, first_cluster):
        data, _ = self.dir_bytes(first_cluster)
        entries, lfn = [], []
        for i in range(0, len(data), 32):
            e = data[i:i + 32]
            if e[0] == 0x00:
                break
            if e[0] == 0xE5:
                lfn = []
                continue
            attr = e[11]
            if attr & 0x3F == 0x0F:
                lfn.append(e)
                continue
            raw = bytearray(e[0:11])
            if raw[0] == 0x05:
                raw[0] = 0xE5
            name11 = bytes(e[0:11])
            base = raw[0:8].decode("cp850").rstrip(" ")
            ext = raw[8:11].decode("cp850").rstrip(" ")
            short = base + ("." + ext if ext else "")
            ntres = e[12]
            disp_base = base.lower() if ntres & 0x08 else base
            disp_ext = ext.lower() if ntres & 0x10 else ext
            display = disp_base + ("." + disp_ext if disp_ext else "")
            long_name = None
            if lfn:
                long_name = self._assemble_lfn(lfn, name11)
                lfn = []
            first = (u16(e, 20) << 16 | u16(e, 26)) if self.type == "FAT32" else u16(e, 26)
            entries.append({"raw_name": name11, "short_name": short, "display_name": display, "long_name": long_name,
                            "name": long_name or display, "attr": attr, "ntres": ntres,
                            "first_cluster": first, "size": u32(e, 28),
                            "wrt_date": u16(e, 24), "wrt_time": u16(e, 22),
                            "is_dir": bool(attr & 0x10), "is_label": bool(attr & 0x08)
                            and not attr & 0x10})
        return entries

    def _assemble_lfn(self, lfn, name11):
        ck = lfn_checksum(name11)
        parts = {}
        for e in lfn:
            if e[13] != ck:
                self.warnings.append("orphan LFN (checksum mismatch) before %r" % name11)
                return None
            parts[e[0] & 0x1F] = e[1:11] + e[14:26] + e[28:32]
        if sorted(parts) != list(range(1, len(parts) + 1)) or not lfn[0][0] & 0x40:
            self.warnings.append("broken LFN sequence before %r" % name11)
            return None
        raw = b"".join(parts[k] for k in sorted(parts))
        name = raw.decode("utf-16-le")
        if "\x00" in name:
            name = name[:name.index("\x00")]
        return name.rstrip("\uffff")

    def label_raw(self):
        data, _ = self.dir_bytes(None)
        for i in range(0, len(data), 32):
            e = data[i:i + 32]
            if e[0] == 0:
                break
            if e[0] != 0xE5 and e[11] & 0x3F != 0x0F and e[11] & 0x08 and not e[11] & 0x10:
                return e[0:11].decode("cp850").rstrip(" ")
        return None

    def walk(self, first_cluster=None, prefix=""):
        out = []
        for e in self.read_dir(first_cluster):
            if e["is_label"] or e["short_name"] in (".", ".."):
                continue
            e = dict(e)
            e["path"] = prefix + "/" + e["name"]
            e["chain_runs"] = runs(self.chain(e["first_cluster"])) if e["first_cluster"] else []
            out.append(e)
            if e["is_dir"]:
                out.extend(self.walk(e["first_cluster"], e["path"]))
        return out

    def verify(self):
        """Structural consistency check, independent of fsck.fat. Returns a list of errors."""
        errs = []
        b = self.bpb
        owner = {}

        def claim(chain, path):
            for c in chain:
                if c in owner:
                    errs.append("cross-linked cluster %d: %s and %s" % (c, owner[c], path))
                else:
                    owner[c] = path

        bits = {"FAT12": 12, "FAT16": 16, "FAT32": 32}[self.type]
        if b["FATSz"] * self.bps * 8 // bits < self.max_cluster + 1:
            errs.append("FAT too small for %d clusters" % b["CountofClusters"])
        fsz = b["FATSz"] * self.bps
        f0 = self.base + b["RsvdSecCnt"] * self.bps
        fats = [self.img[f0 + i * fsz:f0 + (i + 1) * fsz] for i in range(b["NumFATs"])]
        if not (self.type == "FAT32" and b["ExtFlags"] & 0x80):
            for i, f in enumerate(fats[1:], 2):
                if f != fats[0]:
                    errs.append("FAT #%d differs from FAT #1" % i)
        if self.fat(0) & 0xFF != b["Media"]:
            errs.append("FAT[0] low byte 0x%02X != BPB media 0x%02X" % (self.fat(0) & 0xFF, b["Media"]))
        e1 = self.fat(1)
        clean, herr = {"FAT16": (0x8000, 0x4000), "FAT32": (0x08000000, 0x04000000)}.get(self.type, (0, 0))
        if clean and not e1 & clean:
            errs.append("volume dirty: FAT[1] clean-shutdown bit is 0")
        if herr and not e1 & herr:
            errs.append("FAT[1] hard-error bit is 0 (disk I/O error recorded)")
        if self.type == "FAT32":
            bk = b["BkBootSec"]
            if bk not in (0, 0xFFFF):
                o = self.base + bk * self.bps
                if self.img[o:o + 512] != self.img[self.base:self.base + 512]:
                    errs.append("backup boot sector (sector %d) differs from the boot sector" % bk)
            fi = self.fsinfo()
            if not fi["valid_signatures"]:
                errs.append("FSInfo signatures invalid")
            free = self.free_clusters()
            if fi["Free_Count"] not in (0xFFFFFFFF, free):
                errs.append("FSInfo Free_Count %d != counted free clusters %d" % (fi["Free_Count"], free))
            if fi["Nxt_Free"] != 0xFFFFFFFF and not 2 <= fi["Nxt_Free"] <= self.max_cluster:
                errs.append("FSInfo Nxt_Free %d out of range 2..%d" % (fi["Nxt_Free"], self.max_cluster))
            try:
                claim(self.chain(b["RootClus"]), "<root>")
            except FatError as ex:
                errs.append("root directory: %s" % ex)
                return errs
        bad_chars = set(b'"*+,./:;<=>?[\\]|') | set(range(0x61, 0x7B)) | set(range(0, 0x20))

        def walk(first, path, parent):
            try:
                entries = self.read_dir(first)
            except FatError as ex:
                errs.append("%s: %s" % (path or "/", ex))
                return
            seen = set()
            for e in entries:
                if e["is_label"]:
                    if first:
                        errs.append("%s: volume label entry in a subdirectory" % path)
                    continue
                if e["short_name"] == ".":
                    if e["first_cluster"] != first:
                        errs.append("%s: '.' points to %d, expected %d" % (path, e["first_cluster"], first))
                    continue
                if e["short_name"] == "..":
                    if e["first_cluster"] != parent:
                        errs.append("%s: '..' points to %d, expected %d" % (path, e["first_cluster"], parent))
                    continue
                p = path + "/" + e["name"]
                key = e["short_name"].upper()
                if key in seen:
                    errs.append("%s: duplicate 8.3 name %s" % (path or "/", key))
                seen.add(key)
                raw = e["raw_name"]
                if raw[0] == 0x20 or any(c in bad_chars for c in raw[1:]) or \
                        (raw[0] in bad_chars and raw[0] != 0x05):
                    errs.append("%s: invalid 8.3 name bytes %r" % (p, raw))
                fc = e["first_cluster"]
                if fc and not 2 <= fc <= self.max_cluster:
                    errs.append("%s: first cluster %d out of range" % (p, fc))
                    continue
                if e["is_dir"]:
                    if e["size"]:
                        errs.append("%s: directory with size %d (must be 0)" % (p, e["size"]))
                    if not fc:
                        errs.append("%s: directory without a cluster" % p)
                        continue
                    try:
                        ch = self.chain(fc)
                    except FatError as ex:
                        errs.append("%s: %s" % (p, ex))
                        continue
                    claim(ch, p)
                    walk(fc, p, first or 0)
                elif e["size"] == 0:
                    if fc:
                        errs.append("%s: size 0 but first cluster %d" % (p, fc))
                elif not fc:
                    errs.append("%s: size %d but no cluster" % (p, e["size"]))
                else:
                    try:
                        ch = self.chain(fc)
                    except FatError as ex:
                        errs.append("%s: %s" % (p, ex))
                        continue
                    need = (e["size"] + self.cluster_size - 1) // self.cluster_size
                    if len(ch) != need:
                        errs.append("%s: size %d needs %d clusters, chain has %d"
                                    % (p, e["size"], need, len(ch)))
                    claim(ch, p)

        walk(None, "", 0)
        errs.extend("LFN: " + w for w in self.warnings)
        badmark = {"FAT12": 0xFF7, "FAT16": 0xFFF7, "FAT32": 0x0FFFFFF7}[self.type]
        lost = [n for n in range(2, self.max_cluster + 1)
                if self.fat(n) not in (0, badmark) and n not in owner]
        if lost:
            errs.append("%d lost clusters (allocated, not in any chain), first: %s" % (len(lost), lost[:8]))
        return errs

    def read_file(self, e):
        if e["size"] == 0:
            if e["first_cluster"] != 0:
                self.warnings.append("%s: size 0 but first cluster %d" % (e["path"], e["first_cluster"]))
            return b""
        ch = self.chain(e["first_cluster"])
        need = (e["size"] + self.cluster_size - 1) // self.cluster_size
        if len(ch) != need:
            raise FatError("%s: size %d needs %d clusters, chain has %d"
                           % (e["path"], e["size"], need, len(ch)))
        return b"".join(self.cluster(c) for c in ch)[:e["size"]]

    def find(self, path):
        parts = [p for p in path.replace("\\", "/").split("/") if p]
        cl, hit = None, None
        for i, p in enumerate(parts):
            hit = None
            for e in self.read_dir(cl):
                if e["is_label"]:
                    continue
                if p.upper() in (e["short_name"].upper(), (e["long_name"] or "").upper()):
                    hit = e
                    break
            if hit is None:
                raise FatError("not found: " + path)
            hit = dict(hit, path="/" + "/".join(parts[:i + 1]))
            cl = hit["first_cluster"]
        return hit

    def dir_entry_offset(self, path):
        """Absolute byte offset of the 8.3 entry for PATH."""
        parts = [p for p in path.replace("\\", "/").split("/") if p]
        parent = self.find("/".join(parts[:-1]))["first_cluster"] if len(parts) > 1 else None
        data, ch = self.dir_bytes(parent)
        names = [e for e in self.read_dir(parent)]
        target = self.find(path)
        for i in range(0, len(data), 32):
            e = data[i:i + 32]
            if e[0] in (0, 0xE5) or e[11] & 0x3F == 0x0F:
                continue
            base = e[0:8].decode("cp850").rstrip(" ")
            ext = e[8:11].decode("cp850").rstrip(" ")
            if base + ("." + ext if ext else "") == target["short_name"]:
                if ch is None:
                    return self.root_off + i
                c = ch[i // self.cluster_size]
                return self.data_off + (c - 2) * self.cluster_size + i % self.cluster_size
        raise FatError("entry not found: " + path)

    def summary(self):
        b = self.bpb
        d = {"image": os.path.basename(self.path), "image_bytes": len(self.img),
             "mbr": self.mbr is not None, "volume_offset_bytes": self.base,
             "partition_start_lba": self.base // SECTOR,
             "partition_type": None, "fat_type": self.type,
             "bytes_per_sector": b["BytsPerSec"], "sectors_per_cluster": b["SecPerClus"],
             "cluster_size": self.cluster_size, "reserved_sectors": b["RsvdSecCnt"],
             "num_fats": b["NumFATs"], "root_entry_count": b["RootEntCnt"],
             "total_sectors": b["TotSec"], "fat_size_sectors": b["FATSz"],
             "root_cluster": b.get("RootClus"), "fsinfo_sector": b.get("FSInfo"),
             "backup_boot_sector": b.get("BkBootSec"), "hidden_sectors": b["HiddSec"],
             "media": "0x%02X" % b["Media"], "first_data_sector": b["FirstDataSector"],
             "cluster_count": b["CountofClusters"], "free_clusters": self.free_clusters(),
             "volume_id": b.get("VolID"), "bpb_label": (b.get("VolLab") or "").rstrip(" "),
             "root_label": self.label_raw(), "oem_name": b["OEMName"]}
        if self.mbr:
            p = [x for x in self.mbr["partitions"] if x["index"] == self.mbr["used_partition"]][0]
            d["partition_type"] = "0x%02X" % p["type"]
            d["partition_sectors"] = p["sectors"]
            d["disk_signature"] = self.mbr["disk_signature"]
        fi = self.fsinfo()
        if fi:
            d["fsinfo"] = fi
            d["root_dir_cluster_runs"] = runs(self.chain(b["RootClus"]))
        return d


# --------------------------------------------------------------------------- content

def pattern(size, seed=0):
    block = bytes((i + seed) % 251 for i in range(251 * 64))
    out = bytearray()
    while len(out) < size:
        out += block
    # byte i = (i + seed) % 251: block length is a multiple of 251, so the phase is preserved
    return bytes(out[:size])


def standard_content(cluster):
    lines = "".join("%d\r\n" % i for i in range(1000)).encode()
    log = "".join("log line %d\r\n" % i for i in range(1, 21)).encode()
    return [
        ("HELLO.TXT", b"Hello, ChipSharp!\r\n"),
        ("SECTOR.BIN", pattern(512, 1)),
        ("CLUSTER.BIN", pattern(cluster, 2)),
        ("CLUSTP1.BIN", pattern(cluster + 1, 3)),
        ("PATTERN.BIN", pattern(10000, 0)),
        ("EMPTY.TXT", b""),
        ("Long file name.txt", b"This file has a long file name.\r\n"),
        ("lower.txt", b"This file has a lowercase 8.3 name.\r\n"),
        ("DATA/README.TXT", b"This is DATA/README.TXT\r\n"),
        ("DATA/NUMBERS.TXT", lines),
        ("DATA/LOGS/LOG1.TXT", log),
    ]


# --------------------------------------------------------------------------- commands

def cmd_info(a):
    v = Volume(a.img)
    d = v.summary()
    if a.json:
        print(json.dumps(d, indent=2))
        return
    b = v.bpb
    if v.mbr:
        print("MBR: disk signature %s" % v.mbr["disk_signature"])
        for p in v.mbr["partitions"]:
            print("  partition %d: type 0x%02X (%s) start LBA %d, %d sectors, status 0x%02X"
                  % (p["index"], p["type"], p["type_name"], p["start_lba"], p["sectors"], p["status"]))
    else:
        print("no MBR: volume boot sector at sector 0 (superfloppy)")
    print("volume at byte offset %d (LBA %d)" % (v.base, v.base // SECTOR))
    keys = ["OEMName", "BytsPerSec", "SecPerClus", "RsvdSecCnt", "NumFATs", "RootEntCnt", "TotSec16",
            "TotSec32", "TotSec", "Media", "FATSz16", "FATSz32", "FATSz", "HiddSec", "ExtFlags", "FSVer",
            "RootClus", "FSInfo", "BkBootSec", "BootSig", "VolID", "VolLab", "FilSysType",
            "RootDirSectors", "FirstDataSector", "DataSec", "CountofClusters", "FATType"]
    for k in keys:
        if k in b:
            val = b[k]
            if k == "Media":
                val = "0x%02X" % val
            print("  %-16s %s" % (k, val))
    print("  %-16s %d" % ("FreeClusters", d["free_clusters"]))
    print("  %-16s %s" % ("RootLabel", d["root_label"]))
    if "root_dir_cluster_runs" in d:
        print("  %-16s %s" % ("RootDirRuns", d["root_dir_cluster_runs"]))
    fi = v.fsinfo()
    if fi:
        print("  FSInfo: signatures %s, Free_Count %d (0x%08X), Nxt_Free %d (0x%08X)"
              % ("ok" if fi["valid_signatures"] else "BAD", fi["Free_Count"], fi["Free_Count"],
                 fi["Nxt_Free"], fi["Nxt_Free"]))


def cmd_walk(a):
    v = Volume(a.img)
    tree = v.walk()
    if a.json:
        print(json.dumps(tree, indent=2, default=lambda o: o.decode("latin1")))
    else:
        for e in tree:
            print("%-28s %-12s attr=%02X ntres=%02X clus=%-6d size=%-8d runs=%s%s"
                  % (e["path"], e["short_name"], e["attr"], e["ntres"], e["first_cluster"], e["size"],
                     e["chain_runs"][:6], " ..." if len(e["chain_runs"]) > 6 else ""))
    for w in v.warnings:
        print("WARNING: " + w, file=sys.stderr)


def cmd_verify(a):
    v = Volume(a.img)
    errs = v.verify()
    for e in errs:
        print("ERROR: " + e)
    print("VERIFY: %s (%s, %d clusters, %d free)" % ("OK" if not errs else "FAILED", v.type,
                                                    v.bpb["CountofClusters"], v.free_clusters()))
    sys.exit(1 if errs else 0)


def cmd_cat(a):
    v = Volume(a.img)
    sys.stdout.buffer.write(v.read_file(v.find(a.path)))


def cmd_extract(a):
    v = Volume(a.img)
    for e in v.walk():
        p = os.path.join(a.outdir, *e["path"].split("/"))
        if e["is_dir"]:
            os.makedirs(p, exist_ok=True)
        else:
            os.makedirs(os.path.dirname(p), exist_ok=True)
            with open(p, "wb") as f:
                f.write(v.read_file(e))


def cmd_part(a):
    v = Volume(a.img)
    with open(a.out, "wb") as f:
        f.write(v.img[v.base:v.base + v.bpb["TotSec"] * v.bps])


def run_fsck(img, fsck_exe):
    v = Volume(img)
    tmp = None
    target = img
    if v.base:
        fd, tmp = tempfile.mkstemp(suffix=".vol")
        os.close(fd)
        with open(tmp, "wb") as f:
            f.write(v.img[v.base:v.base + v.bpb["TotSec"] * v.bps])
        target = tmp
    try:
        r = subprocess.run([fsck_exe, "-n", "-v", target], capture_output=True, text=True)
    finally:
        if tmp:
            os.unlink(tmp)
    out = (r.stdout + r.stderr).replace(target, os.path.basename(img))
    lines = [l for l in out.splitlines() if l.strip()]
    summary = lines[-1] if lines else ""
    clean = r.returncode == 0 and "Leaving filesystem unchanged" not in out
    return {"clean": clean, "exit_code": r.returncode, "summary": summary,
            "command": "fsck.fat -n -v " + ("<partition extracted from LBA %d>" % (v.base // SECTOR)
                                           if v.base else os.path.basename(img))}, out


def cmd_fsck(a):
    res, out = run_fsck(a.img, a.fsck)
    print(out)
    print("CLEAN" if res["clean"] else "NOT CLEAN (exit %d)" % res["exit_code"])
    sys.exit(0 if res["clean"] else 1)


def host_tree(root):
    files = {}
    for dp, dns, fns in os.walk(root):
        rel = os.path.relpath(dp, root).replace("\\", "/")
        rel = "" if rel == "." else "/" + rel
        for d in dns:
            files[rel + "/" + d] = None
        for fn in fns:
            with open(os.path.join(dp, fn), "rb") as f:
                files[rel + "/" + fn] = f.read()
    return files


def cmd_compare(a):
    v = Volume(a.img)
    exp = host_tree(a.dir)
    got = {}
    for e in v.walk():
        got[e["path"]] = None if e["is_dir"] else v.read_file(e)
    ok = True
    for p in sorted(set(exp) | set(got)):
        if p not in got:
            print("MISSING in image: " + p)
            ok = False
        elif p not in exp:
            print("EXTRA in image:   " + p)
            ok = False
        elif exp[p] != got[p]:
            print("DIFFERS:          %s (expected %s bytes, image %s bytes)"
                  % (p, None if exp[p] is None else len(exp[p]), None if got[p] is None else len(got[p])))
            ok = False
    for w in v.warnings:
        print("WARNING: " + w)
    print("MATCH" if ok else "MISMATCH")
    sys.exit(0 if ok else 1)


def cmd_content(a):
    for rel, data in standard_content(a.cluster):
        p = os.path.join(a.dir, *rel.split("/"))
        os.makedirs(os.path.dirname(p), exist_ok=True)
        with open(p, "wb") as f:
            f.write(data)


def cmd_gen(a):
    os.makedirs(os.path.dirname(os.path.abspath(a.file)), exist_ok=True)
    with open(a.file, "wb") as f:
        f.write(pattern(a.size, a.seed))


def chs(lba):
    heads, spt = 255, 63
    c = lba // (heads * spt)
    if c > 1023:
        return bytes([0xFE, 0xFF, 0xFF])
    h = (lba // spt) % heads
    s = lba % spt + 1
    return bytes([h, ((c >> 2) & 0xC0) | s, c & 0xFF])


def cmd_mbr(a):
    total, start, count, ptype = a.total, a.start, a.count, int(a.type, 0)
    if (start + count) * SECTOR > total:
        sys.exit("partition does not fit")
    with open(a.img, "wb") as f:
        f.truncate(total)
        mbr = bytearray(SECTOR)
        struct.pack_into("<I", mbr, 440, int(a.disk_sig, 16))
        e = bytes([0x00]) + chs(start) + bytes([ptype]) + chs(start + count - 1) + \
            struct.pack("<II", start, count)
        mbr[446:462] = e
        mbr[510:512] = b"\x55\xAA"
        f.seek(0)
        f.write(mbr)


def patch(path, offset, data):
    with open(path, "r+b") as f:
        f.seek(offset)
        f.write(data)


def cmd_fsinfo(a):
    v = Volume(a.img)
    if v.type != "FAT32":
        sys.exit("not FAT32")
    o = v.base + v.bpb["FSInfo"] * v.bps
    actual = v.free_clusters()
    v.close()
    if a.free is not None:
        val = {"unknown": 0xFFFFFFFF, "actual": actual}.get(a.free)
        val = int(a.free, 0) if val is None else val
        patch(a.img, o + 488, struct.pack("<I", val))
    if a.next is not None:
        val = 0xFFFFFFFF if a.next == "unknown" else int(a.next, 0)
        patch(a.img, o + 492, struct.pack("<I", val))
    if a.lead_sig is not None:
        patch(a.img, o, struct.pack("<I", int(a.lead_sig, 0)))
    print(json.dumps(Volume(a.img).fsinfo()))


def cmd_ntres(a):
    v = Volume(a.img)
    off = v.dir_entry_offset(a.path)
    v.close()
    patch(a.img, off + 12, bytes([int(a.value, 0)]))


def cmd_badbpb(a):
    with open(a.img, "rb") as f:
        img = f.read(SECTOR)
    off = 0
    if not looks_like_vbr(img[:SECTOR]) and img[510:512] == b"\x55\xAA":
        parts = parse_mbr(img[:SECTOR])["partitions"]
        off = parts[0]["start_lba"] * SECTOR
    patch(a.img, off + 11, b"\x00\x00\x00")  # BytsPerSec = 0, SecPerClus = 0


def sevenzip_props(img, sevenzip):
    """'7z l -slt' header blocks (archive properties) as a list of dicts. For an MBR image 7-Zip
    reports the MBR, the partition item (with Offset) and then the FAT volume inside it."""
    r = subprocess.run([sevenzip, "l", "-slt", img], capture_output=True, text=True)
    if r.returncode != 0:
        raise FatError("7z list failed: " + r.stdout + r.stderr)
    head = r.stdout.split("\n----------\n")[0]
    blocks, cur = [], None
    for line in head.splitlines():
        if line.startswith("Path = "):
            cur = {}
            blocks.append(cur)
        if cur is not None and " = " in line:
            k, val = line.split(" = ", 1)
            cur[k.strip()] = val.strip()
    return blocks


def sevenzip_tree(img, sevenzip):
    """Extract with 7-Zip into a temp dir; returns {path: bytes|None}. 7-Zip opens the MBR,
    then the single FAT partition inside it, by itself."""
    tmp = tempfile.mkdtemp(prefix="fat7z-")
    try:
        r = subprocess.run([sevenzip, "x", "-y", "-o" + tmp, img], capture_output=True, text=True)
        if r.returncode != 0:
            raise FatError("7z extract failed: " + r.stdout + r.stderr)
        return host_tree(tmp)
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


def pyfat_tree(img, offset):
    import warnings
    warnings.simplefilter("ignore")
    from pyfatfs.PyFatFS import PyFatFS
    fs = PyFatFS(img, offset=offset, read_only=True)
    out = {}
    try:
        for path, dirs, files in fs.walk("/"):
            for d in dirs:
                p = path.rstrip("/") + "/" + d.name
                de = fs._get_dir_entry(p)
                out[p] = {"is_dir": True, "first_cluster": de.get_cluster(),
                          "short_name": de.get_short_name(), "size": 0, "data": None}
            for fi in files:
                p = path.rstrip("/") + "/" + fi.name
                de = fs._get_dir_entry(p)
                out[p] = {"is_dir": False, "first_cluster": de.get_cluster(),
                          "short_name": de.get_short_name(), "size": de.filesize,
                          "data": fs.readbytes(p)}
        chains = {}
        for p, e in out.items():
            if e["first_cluster"]:
                chains[p] = list(fs.fs.get_cluster_chain(e["first_cluster"]))
        info = {"fat_type": fs.fs.fat_type}
    finally:
        fs.close()
    return out, chains, info


def cmd_pyfat(a):
    v = Volume(a.img)
    tree, chains, info = pyfat_tree(a.img, v.base)
    print("pyfatfs: FAT%s" % info["fat_type"])
    for p, e in sorted(tree.items()):
        print("%-28s %-12s %s clus=%d size=%d" % (p, e["short_name"], "DIR " if e["is_dir"] else "FILE",
                                                 e["first_cluster"], e["size"]))


# Per-image expectations; the manifest command fails if an image does not match.
SPEC = {
    "fat16-super.img": {"fat_type": "FAT16", "mbr": False, "desc": "FAT16 superfloppy (VBR at sector 0), 2 KiB clusters", "formatter": "mkfs.fat 4.2"},
    "fat16-mbr.img": {"fat_type": "FAT16", "mbr": True, "desc": "FAT16 in MBR partition type 0x06 at LBA 2048, 512 B clusters", "formatter": "mkfs.fat 4.2 --offset 2048"},
    "fat16-mformat.img": {"fat_type": "FAT16", "mbr": True, "desc": "FAT16 in MBR partition type 0x0E at LBA 2048, 1 KiB clusters, formatted by mtools (different layout choices than mkfs.fat)", "formatter": "mformat 4.0.50"},
    "fat32-super.img": {"fat_type": "FAT32", "mbr": False, "desc": "FAT32 superfloppy, 512 B clusters, cluster count just above 65525, FSInfo valid", "formatter": "mkfs.fat 4.2"},
    "fat32-mbr.img": {"fat_type": "FAT32", "mbr": True, "desc": "FAT32 in MBR partition type 0x0C at LBA 2048, 512 B clusters, formatted by mtools", "formatter": "mformat 4.0.50"},
    "fat32-mbr-mkfs.img": {"fat_type": "FAT32", "mbr": True, "desc": "FAT32 in MBR partition type 0x0C at LBA 2048, 512 B clusters, formatted by mkfs.fat", "formatter": "mkfs.fat 4.2 --offset 2048"},
    "fat16-full.img": {"fat_type": "FAT16", "mbr": False, "desc": "FAT16 superfloppy nearly full (FILL.BIN), fewer than 10 free clusters", "formatter": "mkfs.fat 4.2"},
    "fat32-full.img": {"fat_type": "FAT32", "mbr": False, "desc": "FAT32 superfloppy nearly full (FILL.BIN), fewer than 10 free clusters, FSInfo free count correct", "formatter": "mkfs.fat 4.2"},
    "fat16-frag.img": {"fat_type": "FAT16", "mbr": False, "desc": "FAT16: FRAG.BIN is fragmented (A.BIN, B.BIN, C.BIN written, B.BIN deleted, FRAG.BIN bigger than the gap)", "formatter": "mkfs.fat 4.2"},
    "fat32-frag.img": {"fat_type": "FAT32", "mbr": False, "desc": "FAT32: fragmented FRAG.BIN and a root directory whose cluster chain is not contiguous (40 extra root files)", "formatter": "mkfs.fat 4.2"},
    "fat12-floppy.img": {"fat_type": "FAT12", "mbr": False, "desc": "FAT12 1.44 MB floppy: 2 FATs of 9 sectors, 224 root entries, 512 B clusters, media 0xF0, formatted by mtools", "formatter": "mformat 4.0.50"},
    "fat12-mkfs.img": {"fat_type": "FAT12", "mbr": False, "desc": "FAT12 superfloppy, 2 KiB clusters", "formatter": "mkfs.fat 4.2"},
    "fat12-frag.img": {"fat_type": "FAT12", "mbr": False, "desc": "FAT12: BIG.BIN's chain across both of the FAT's sector boundaries (the entries of clusters 341 and 682 have a byte in each sector), fragmented FRAG.BIN", "formatter": "mkfs.fat 4.2"},
    "fat32-fsinfo-unknown.img": {"fat_type": "FAT32", "mbr": False, "desc": "fat32-super with FSInfo Free_Count and Nxt_Free = 0xFFFFFFFF (unknown)", "formatter": "mkfs.fat 4.2 + Python patch"},
    "fat32-fsinfo-bad.img": {"fat_type": "FAT32", "mbr": False, "desc": "fat32-super with out-of-range FSInfo: Free_Count > cluster count, Nxt_Free > max cluster (driver must range-check)", "formatter": "mkfs.fat 4.2 + Python patch"},
}
ERROR_SPEC = {
    "blank.img": "4 MiB of zeros: no MBR, no BPB, no 0x55AA (unformatted card)",
    "mbr-nofs.img": "valid MBR (one type 0x0C partition at LBA 2048) but the partition is all zeros",
    "mbr-badbpb.img": "valid MBR (type 0x0E partition at LBA 2048) + FAT16 volume whose BPB is corrupt (BytsPerSec=0, SecPerClus=0; jump, OEM name, 0x55AA and FATs kept)",
    "super-badbpb.img": "4 MiB superfloppy FAT16 whose BPB is corrupt (BytsPerSec=0, SecPerClus=0; jump, OEM name, 0x55AA and FATs kept); there is no MBR either",
}


def cmd_manifest(a):
    images = []
    ok = True
    for name in sorted(os.listdir(a.imgdir)):
        if not name.endswith(".img"):
            continue
        p = os.path.join(a.imgdir, name)
        data = open(p, "rb").read()
        rec = {"file": name, "bytes": len(data), "sha256": sha256(data)}
        gz = p + ".gz"
        if os.path.exists(gz):
            g = open(gz, "rb").read()
            rec.update({"gz_file": name + ".gz", "gz_bytes": len(g), "gz_sha256": sha256(g)})
            import gzip
            if gzip.decompress(g) != data:
                print("ERRORS in %s: .gz does not decompress to the image" % name)
                ok = False
        if name in ERROR_SPEC:
            rec["kind"] = "error-path"
            rec["description"] = ERROR_SPEC[name]
            try:
                Volume(p)
                rec["parser_result"] = "UNEXPECTEDLY PARSED"
                ok = False
            except FatError as ex:
                rec["parser_result"] = "rejected: " + str(ex)
            r = subprocess.run([a.sevenzip, "l", p], capture_output=True, text=True)
            rec["sevenzip_result"] = "rejected (exit %d)" % r.returncode if r.returncode else "OPENED"
            if r.returncode == 0:
                ok = False
            print("ok   %-26s rejected by raw parser and 7-Zip" % name if r.returncode and
                  rec["parser_result"].startswith("rejected") else "ERRORS in " + name)
            images.append(rec)
            continue
        spec = SPEC.get(name)
        if spec is None:
            print("WARNING: no SPEC for " + name)
            continue
        v = Volume(p)
        s = v.summary()
        rec.update({"kind": "formatted", "description": spec["desc"], "formatted_by": spec["formatter"]})
        rec.update(s)
        del rec["image"]
        errs = []
        if s["fat_type"] != spec["fat_type"]:
            errs.append("FAT type %s, expected %s" % (s["fat_type"], spec["fat_type"]))
        if s["mbr"] != spec["mbr"]:
            errs.append("MBR mismatch")
        # three independent readers: raw parser, pyfatfs, 7-Zip; plus the staged host tree
        raw = {e["path"]: e for e in v.walk()}
        pyt, pych, pyinfo = pyfat_tree(p, v.base)
        z7 = sevenzip_tree(p, a.sevenzip)
        exp = host_tree(os.path.join(a.content, name[:-4]))
        rec["pyfatfs_fat_type"] = "FAT%s" % pyinfo["fat_type"]
        if rec["pyfatfs_fat_type"] != s["fat_type"]:
            errs.append("pyfatfs says " + rec["pyfatfs_fat_type"])
        props = sevenzip_props(p, a.sevenzip)
        fatp = [b for b in props if b.get("Type") == "FAT"]
        if not fatp:
            errs.append("7-Zip did not see a FAT volume")
        else:
            fp = fatp[-1]
            rec["sevenzip_view"] = {k: fp.get(k) for k in ("File System", "Cluster Size", "Free Space",
                                                            "Headers Size", "Label", "ID")}
            if fp.get("File System") != s["fat_type"]:
                errs.append("7-Zip file system %s" % fp.get("File System"))
            if int(fp.get("Cluster Size", 0)) != s["cluster_size"]:
                errs.append("7-Zip cluster size %s" % fp.get("Cluster Size"))
            if int(fp.get("Free Space", -1)) != s["free_clusters"] * s["cluster_size"]:
                errs.append("7-Zip free space %s != %d" % (fp.get("Free Space"),
                                                           s["free_clusters"] * s["cluster_size"]))
            if (fp.get("Label") or "").rstrip() != "CHIPSHARP":
                errs.append("7-Zip label %r" % fp.get("Label"))
        mbrp = [b for b in props if b.get("Type") == "MBR"]
        if bool(mbrp) != s["mbr"]:
            errs.append("7-Zip MBR detection differs (%s)" % bool(mbrp))
        if s["mbr"]:
            part = [b for b in props if "Offset" in b]
            rec["sevenzip_view"]["partition"] = part[0] if part else None
            if not part or int(part[0]["Offset"]) != v.base:
                errs.append("7-Zip partition offset differs")
        keys = {k.upper(): k for k in raw}
        for name_set, label in ((pyt, "pyfatfs"), (z7, "7-Zip"), (exp, "staged content")):
            up = {k.upper() for k in name_set}
            if up != set(keys):
                errs.append("%s path set differs: only-%s=%s only-raw=%s" % (
                    label, label, sorted(up - set(keys)), sorted(set(keys) - up)))
        files = []
        for path in sorted(raw, key=lambda x: (x.count("/"), x.upper())):
            e = raw[path]
            item = {"path": path, "short_name": e["short_name"], "long_name": e["long_name"],
                    "is_dir": e["is_dir"], "attr": "0x%02X" % e["attr"], "ntres": "0x%02X" % e["ntres"],
                    "first_cluster": e["first_cluster"], "size": e["size"],
                    "cluster_runs": e["chain_runs"]}
            if len(e["chain_runs"]) > 1:
                item["fragmented"] = True
            pe = next((x for k, x in pyt.items() if k.upper() == path.upper()), None)
            ze = next((x for k, x in z7.items() if k.upper() == path.upper()), "absent")
            he = next((x for k, x in exp.items() if k.upper() == path.upper()), "absent")
            if pe is None:
                errs.append("pyfatfs missing " + path)
                continue
            if pe["first_cluster"] != e["first_cluster"]:
                errs.append("%s first cluster raw=%d pyfatfs=%d" % (path, e["first_cluster"], pe["first_cluster"]))
            if e["first_cluster"] and runs(pych.get(next(k for k in pyt if k.upper() == path.upper()), [])) != e["chain_runs"]:
                errs.append("%s cluster chain differs between raw parser and pyfatfs" % path)
            if not e["is_dir"]:
                rd = v.read_file(e)
                item["sha256"] = sha256(rd)
                if pe["data"] != rd or pe["size"] != e["size"]:
                    errs.append("%s content differs raw vs pyfatfs" % path)
                if ze != rd:
                    errs.append("%s content differs raw vs 7-Zip" % path)
                if he != rd:
                    errs.append("%s content differs from staged content" % path)
                if e["size"] == 0 and e["first_cluster"] != 0:
                    errs.append("%s empty file with first cluster %d" % (path, e["first_cluster"]))
            files.append(item)
        rec["files"] = files
        rec["checked_by"] = ["fatimg.py raw parser + verify", "pyfatfs 1.1.0", "7-Zip 26.06 extract",
                             "staged content tree", "fsck.fat 4.2 -n -v"]
        verrs = Volume(p).verify()
        rec["verify"] = verrs or "OK"
        if name == "fat32-fsinfo-bad.img":
            if not verrs:
                errs.append("fatimg verify did not flag the out-of-range FSInfo")
        elif verrs:
            errs.append("fatimg verify: " + "; ".join(verrs))
        fres, fout = run_fsck(p, a.fsck)
        rec["fsck"] = fres
        if name.startswith("fat32-fsinfo-"):
            rec["fsck"]["messages"] = [l.strip() for l in fout.splitlines() if "ree cluster summary" in l]
            if name == "fat32-fsinfo-unknown.img":
                rec["fsck"]["expected"] = ("clean (0xFFFFFFFF is legal); fsck.fat only notes "
                                           "'Free cluster summary uninitialized'")
                if not fres["clean"] or not rec["fsck"]["messages"]:
                    errs.append("fsck result for unknown FSInfo not as expected")
            else:
                rec["fsck"]["expected"] = "not clean: 'Free cluster summary wrong' (Free_Count out of range)"
                if fres["clean"]:
                    errs.append("fsck clean but FSInfo Free_Count is out of range")
        elif not fres["clean"]:
            errs.append("fsck.fat not clean: " + fout[-400:])
        if s.get("fsinfo") and not name.startswith("fat32-fsinfo-"):
            if s["fsinfo"]["Free_Count"] != s["free_clusters"]:
                errs.append("FSInfo free count %d != actual %d" % (s["fsinfo"]["Free_Count"], s["free_clusters"]))
        if v.warnings:
            rec["parser_warnings"] = v.warnings
        if errs:
            ok = False
            rec["ERRORS"] = errs
            print("ERRORS in %s:\n  %s" % (name, "\n  ".join(errs)))
        else:
            print("ok   %-26s %s %s clusters=%d free=%d fsck=%s" % (
                name, s["fat_type"], "MBR@%d" % s["partition_start_lba"] if s["mbr"] else "super",
                s["cluster_count"], s["free_clusters"], "clean" if fres["clean"] else "expected-dirty"))
        images.append(rec)
    doc = {"generated_by": "fatimg.py manifest (raw parser + pyfatfs 1.1.0 + 7-Zip 26.06 + fsck.fat 4.2)",
           "notes": ["paths are as a reader shows them: long name if present, else the 8.3 name with NTRes case bits applied",
                     "cluster_runs = [[first_cluster, length], ...] in chain order; >1 run means fragmented",
                     "free_clusters is counted from FAT #1; fsinfo.Free_Count is the hint stored in FSInfo",
                     "file content patterns: byte i = (i + seed) % 251; PATTERN.BIN seed 0, SECTOR.BIN 1, CLUSTER.BIN 2, CLUSTP1.BIN 3, FILL.BIN 4, A/B/C/FRAG.BIN 5/6/7/8, Fnn.BIN 100+nn"],
           "images": images}
    with open(a.out, "w", newline="\n") as f:
        json.dump(doc, f, indent=2)
        f.write("\n")
    print("manifest written: %s (%s)" % (a.out, "ALL OK" if ok else "WITH ERRORS"))
    sys.exit(0 if ok else 1)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sp = ap.add_subparsers(dest="cmd", required=True)
    p = sp.add_parser("info"); p.add_argument("img"); p.add_argument("--json", action="store_true"); p.set_defaults(f=cmd_info)
    p = sp.add_parser("walk"); p.add_argument("img"); p.add_argument("--json", action="store_true"); p.set_defaults(f=cmd_walk)
    p = sp.add_parser("verify"); p.add_argument("img"); p.set_defaults(f=cmd_verify)
    p = sp.add_parser("cat"); p.add_argument("img"); p.add_argument("path"); p.set_defaults(f=cmd_cat)
    p = sp.add_parser("extract"); p.add_argument("img"); p.add_argument("outdir"); p.set_defaults(f=cmd_extract)
    p = sp.add_parser("part"); p.add_argument("img"); p.add_argument("out"); p.set_defaults(f=cmd_part)
    p = sp.add_parser("fsck"); p.add_argument("img"); p.add_argument("--fsck", default=DEFAULT_FSCK); p.set_defaults(f=cmd_fsck)
    p = sp.add_parser("compare"); p.add_argument("img"); p.add_argument("dir"); p.set_defaults(f=cmd_compare)
    p = sp.add_parser("content"); p.add_argument("dir"); p.add_argument("cluster", type=int); p.set_defaults(f=cmd_content)
    p = sp.add_parser("gen"); p.add_argument("file"); p.add_argument("size", type=int); p.add_argument("--seed", type=int, default=0); p.set_defaults(f=cmd_gen)
    p = sp.add_parser("mbr"); p.add_argument("img"); p.add_argument("total", type=int); p.add_argument("start", type=int)
    p.add_argument("count", type=int); p.add_argument("type"); p.add_argument("--disk-sig", default="C5A75D00"); p.set_defaults(f=cmd_mbr)
    p = sp.add_parser("fsinfo"); p.add_argument("img"); p.add_argument("--free"); p.add_argument("--next")
    p.add_argument("--lead-sig"); p.set_defaults(f=cmd_fsinfo)
    p = sp.add_parser("ntres"); p.add_argument("img"); p.add_argument("path"); p.add_argument("value"); p.set_defaults(f=cmd_ntres)
    p = sp.add_parser("badbpb"); p.add_argument("img"); p.set_defaults(f=cmd_badbpb)
    p = sp.add_parser("manifest"); p.add_argument("out"); p.add_argument("imgdir"); p.add_argument("content")
    p.add_argument("--sevenzip", default=DEFAULT_7Z); p.add_argument("--fsck", default=DEFAULT_FSCK); p.set_defaults(f=cmd_manifest)
    p = sp.add_parser("pyfat"); p.add_argument("img"); p.set_defaults(f=cmd_pyfat)
    a = ap.parse_args()
    try:
        a.f(a)
    except FatError as ex:
        sys.exit("fatimg: " + str(ex))


if __name__ == "__main__":
    main()
