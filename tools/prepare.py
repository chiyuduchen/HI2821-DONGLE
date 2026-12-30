"""Prepare a private working copy. Does not download, flash, or modify SDK inputs."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import struct
import zipfile

ROOT = Path(__file__).resolve().parents[1]
EKS = 'c42d0d5ff09c2d11cf71ec6b2ec606b0a5760e05ca49c209294f84bd3ed3d8b5'
BOOT = '0e2a03bb343e449447c54a7e7b09ded7b84a45ded159c3eea999e641077ec5ad'
CC = Path('tools/bin/compiler/riscv/cc_riscv32_musl_b010/cc_riscv32_musl_fp_win')
TARGET = {'bs21':'standard-bs21-n1100', 'bs21e':'standard-bs21e-1100e'}


def require(ok, message):
    if not ok:
        raise SystemExit(message)


def sha(data):
    return hashlib.sha256(data).hexdigest()


def recipe(name):
    return json.loads((ROOT/'sdk'/(name+'.json')).read_text(encoding='utf8'))


def patch(root, chip):
    for name, spec in recipe(chip).items():
        path = root/name
        raw = path.read_text(encoding='utf8')
        require(sha(raw.encode()) == spec['base_sha256'], 'SDK input differs: '+name)
        lines = raw.splitlines(True)
        for start, end, extra in reversed(spec['edits']):
            lines[start:end] = extra
        result = ''.join(lines).encode()
        require(sha(result) == spec['result_sha256'], 'Edit mismatch: '+name)
        path.write_bytes(result)


def prepare_bs21(root, donor, archive, boot):
    require(archive and boot, 'bs21 needs --eks and --boot')
    require(sha(archive.read_bytes()) == EKS, 'Wrong EKS ZIP. See README for the pinned revision.')
    blob = boot.read_bytes()
    require(sha(blob) == BOOT, 'Unexpected reference package')
    with zipfile.ZipFile(archive) as z:
        prefix = z.namelist()[0].split('/')[0]+'/'
        for item in z.infolist():
            if item.is_dir():
                continue
            require(item.filename.startswith(prefix), 'ZIP root mismatch')
            dest = root/item.filename[len(prefix):]
            require(dest.resolve().is_relative_to(root), 'Unsafe ZIP path')
            dest.parent.mkdir(parents=True, exist_ok=True)
            with z.open(item) as src, dest.open('xb') as f:
                shutil.copyfileobj(src, f)
    patch(root, 'bs21')
    # The 512 KiB layout has no FOTA storage. Keep normal UART packaging only.
    cfg = root/'build/config/target_config/bs21'
    config = cfg/'config.py'
    text = config.read_text(encoding='utf8')
    require(text.count("'upg_pkg': ['application']") == 1, 'Unknown packaging rules')
    config.write_bytes(text.replace("'upg_pkg': ['application']", "'upg_pkg': []").encode())
    shutil.copyfile(ROOT/'sdk/bs21-tp78-demo-512k.json',cfg/'flash_sector_config/bs21-tp78-demo-512k.json')
    for name in recipe('wireless'):
        dest = root/name.replace('/standard-bs21e-1100e/', '/v7-gitee/standard-bs21e-1100e/')
        dest.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(donor/name,dest)
    gm = Path('open_source/GmSSL3.1.1')
    shutil.copytree(donor/gm/'include',root/gm/'include',dirs_exist_ok=True)
    (root/gm/'src').mkdir(exist_ok=True)
    shutil.copyfile(donor/gm/'src/aes.c', root/gm/'src/aes.c')
    for lic in (donor/gm).glob('LICENSE*'):
        if lic.is_file():
            shutil.copyfile(lic,root/gm/lic.name)
    for sub in ['bin','libexec/gcc/riscv32-linux-musl/7.3.0','riscv32-linux-musl/bin']:
        for dll in ['libgcc_s_dw2-1.dll','libssp-0.dll','libwinpthread-1.dll']:
            path = CC/sub/dll
            shutil.copyfile(donor/path,root/path)
    # Only loader + Flashboot A/B. The SDK builds the partition and NV locally.
    folder = root/'interim_binary/bs21/bin/boot_bin'
    for i, sub in [(0,'loaderboot-bs21-n1100'),(2,'flashboot-bs21-n1100'),(3,'flashboot-bs21-n1100')]:
        name, off, size = struct.unpack_from('<32sII',blob,12+i*52)
        name = name.rstrip(bytes(1)).decode()
        for dest in [folder,folder/sub]:
            (dest/name).write_bytes(blob[off:off+size])


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('chip',choices=TARGET)
    p.add_argument('--gitee',type=Path,required=True,help='Legacy fbb_bs2x src directory')
    p.add_argument('--eks',type=Path,help='Pinned BS21 SDK zip')
    p.add_argument('--boot',type=Path,help='Reference dongle fwpkg (three boot components only)')
    p.add_argument('--out',type=Path,required=True,help='New private build directory outside the release')
    args = p.parse_args()
    donor, root = args.gitee.resolve(), args.out.resolve()
    require((donor/'build.py').is_file(), 'Use the Gitee src folder containing build.py')
    require(not root.exists() and not root.is_relative_to(donor) and not root.is_relative_to(ROOT),
            'Choose an unused path outside the donor and handoff directories')
    require(str(root).isascii() and ' ' not in str(root),'Use a short ASCII output path without spaces')
    for name, digest in recipe('wireless').items():
        require(sha((donor/name).read_bytes()) == digest, 'Gitee library mismatch: '+name)
    if args.chip == 'bs21':
        prepare_bs21(root,donor,args.eks,args.boot)
    else:
        def skip(folder,names):
            return [n for n in names if n in ('.git','__pycache__') or (n=='output' and Path(folder)==donor)]
        shutil.copytree(donor,root,ignore=skip)
        patch(root,'bs21e')
    sample = root/'application/samples/custom'
    shutil.copytree(ROOT/'firmware'/args.chip,sample,dirs_exist_ok=True)
    print('Prepared',root)
    print('Run inside it: python build.py',TARGET[args.chip],'-ninja -j8')


if __name__ == '__main__':
    main()
