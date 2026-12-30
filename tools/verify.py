"""Check baseline build outputs without opening devices or relying on old images."""
import argparse
import binascii
import hashlib
import lzma
from pathlib import Path
import re
import struct
from prepare import ROOT, TARGET, recipe, require, sha


def verify_fota(data, signed):
    require(0x8d0 < len(data) <= 0x5e000 and len(data) % 16 == 0, 'FOTA length')
    require(struct.unpack_from('<II', data, 0x520) == (0x800, 48) and
            struct.unpack_from('<I', data, 0x548)[0] == 1, 'Expected one image')
    for start, end, pos in [(0x500, 0x600, 0x600), (0x800, 0x830, 0x528),
                            (0x830, 0x8d0, 0x80c), (0x8d0, len(data), 0x840)]:
        require(hashlib.sha256(data[start:end]).digest() == data[pos:pos+32], 'FOTA digest mismatch')
    require(struct.unpack_from('<III', data, 0x800) == (0x4b0f2d2d, 0x830, len(data)-0x830), 'Image table')
    require(struct.unpack_from('<4I', data, 0x830) ==
            (0x464f5451, 0x4b0f2d2d, 0x8d0, len(data)-0x8d0), 'Image header')
    payload = data[0x8d0:]
    require(payload[13:16] == bytes(3), 'LZMA alignment')
    decoder = lzma.LZMADecompressor(format=lzma.FORMAT_ALONE, memlimit=16*1024*1024)
    unpacked = decoder.decompress(payload[:13]+payload[16:], max_length=len(signed)+1)
    pad = decoder.unused_data
    require(decoder.eof and unpacked == signed and len(pad) < 16 and not any(pad), 'FOTA content')
    print('FOTA bytes', len(data), 'application round trip OK')


def verify(chip, sdk):
    target = TARGET[chip]
    extended = chip == 'bs21e'
    out = sdk/'output'/chip
    app = out/'acore'/target
    blob = (out/'fwpkg'/target/(chip+'_all_in_one.fwpkg')).read_bytes()
    cap, nv, fota = (0x88000, 0xfe000, (0x9d000, 0x61000)) if extended else (0x69000, 0x7e000, (0x51000, 0))
    magic, crc, count, size = struct.unpack_from('<IHHI', blob)
    off = 12 + 6*52
    require((magic, count, size) == (0xefbeaddf, 6, len(blob)) and
            binascii.crc_hqx(blob[6:off], 0) == crc, 'Container header or CRC16')
    names = ['loaderboot_sign.bin', 'partition.bin', 'flashboot_sign_a.bin',
             'flashboot_sign_b.bin', 'application_sign.bin', chip+'_all_nv.bin']
    layout = [(0, 0, 0), (0x90100000, 0x1000, 1), (0x90101000, 0xa000, 1),
              (0x9010b000, 0xa000, 1), (0x90115000, cap, 1), (0x90100000+nv, 0x2000, 1)]
    parts = []
    pins = recipe('images')[chip]
    for i, name in enumerate(names):
        label, pos, n, addr, limit, kind = struct.unpack_from('<32sIIIII', blob, 12+52*i)
        require(label.rstrip(bytes(1)) == name.encode() and (addr, limit, kind) == layout[i], 'Layout: '+name)
        require(pos == off and n > 0 and (not i or n <= limit) and
                blob[pos+n:pos+n+16] == bytes(16), 'Size or padding: '+name)
        part = blob[pos:pos+n]
        if i != 4:
            require(sha(part) == pins[name], 'Non-application image changed: '+name)
        parts.append(part)
        off = pos+n+16
    require(off == size, 'Trailing data')
    table = (0x1000, 0xa000, 0xb000, 0xa000, 0x15000, cap, nv, 0x2000, *fota)
    require(struct.unpack_from('<10I', parts[1], 28) == table, 'Partition mismatch')
    signed = parts[4]
    raw = (app/'application.bin').read_bytes()
    require(signed == (app/'application_sign.bin').read_bytes() and
            signed[768:-64] == raw + bytes(-len(raw) % 16), 'Signed application content')
    require(hashlib.sha256(signed[768:-64]).digest() == signed[0x128:0x148], 'Application hash')
    require((b'[H14] v14E BS21E' if extended else b'[H13] v13 BS21') in raw, 'Unexpected application')
    entry = struct.unpack_from('<I', (app/'application.elf').read_bytes(), 24)[0]
    require(entry == 0x90115300, 'Application entry')
    linked = (app/'application.map').read_text(errors='replace').replace('\\','/')
    libraries = set(re.findall(r'protocol/bt/[^\s(]+\.a\(', linked))
    for path, digest in recipe('wireless').items():
        if not extended:
            path = path.replace('/standard-bs21e-', '/v7-gitee/standard-bs21e-')
        require(path+'(' in libraries and sha((sdk/path).read_bytes()) == digest, 'Radio library: '+path)
    s = {}
    for line in (app/'application.nm').read_text(errors='replace').splitlines():
        fields = line.split('|')
        if len(fields) > 1 and re.fullmatch('[a-fA-F0-9]{8}', fields[1]):
            s[fields[0].strip()] = int(fields[1], 16)
    patches = [k for k in s if '$patch$' in k and k.endswith('_hard')]
    require(struct.unpack_from('<III', raw, 0x500) == (0, 0x40000, 73) and len(patches) == 73, 'ROM patch count')
    sources = struct.unpack_from('<73I', raw, 0x50c)
    require(len(set(sources)) == 73 and set(sources) == {s[k.split('$')[0]] | 1 for k in patches}, 'ROM patch sources')
    require(struct.unpack_from('<I', raw, s['__zinitcall_run_probe_entry']-entry)[0] == s['probe_entry'], 'Probe entry')
    require(s['__data_end__'] == s['__hid_begin__'] and s['__hid_end__'] == s['g_intheap_begin'] and
            s['__hid_end__']-s['__hid_begin__'] == 7744 and s['__bss_end__'] < 0x50000 and
            s['g_intheap_size'] >= 45056 and s['g_intheap_begin']+s['g_intheap_size'] == 0x2000ff00, 'RAM budget')
    for file in (ROOT/'firmware'/chip).iterdir():
        if file.is_file() and file.suffix in ('.h', '.c', '.txt'):
            require(file.read_bytes() == (sdk/'application/samples/custom'/file.name).read_bytes(), 'Stale SDK source: '+file.name)
    if extended:
        verify_fota((app/'fota.fwpkg').read_bytes(), signed)
    print(chip, 'container', size, 'SHA256', sha(blob))
    print('Signed', len(signed), 'free', cap-len(signed), 'heap', s['g_intheap_size'], 'BSS end', hex(s['__bss_end__']))
    print('PASS offline layout, application, six pinned radio libraries, ROM patch table and RAM')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('chip', choices=TARGET)
    parser.add_argument('sdk', type=Path)
    args = parser.parse_args()
    verify(args.chip, args.sdk)
