"""Exits 1 unless each Windows executable given carries an icon, an icon group and version information.

Reads the PE resource directory's top level only: enough to see what Explorer will show, without Windows (ADR 0030).
"""
import struct
import sys

NAMES = {3: "icon", 14: "icon group", 16: "version", 24: "manifest"}
REQUIRED = (3, 14, 16)


def resource_types(data):
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    if data[pe:pe + 4] != b"PE\0\0":
        raise ValueError("not a PE file")
    sections = struct.unpack_from("<H", data, pe + 6)[0]
    optional_size = struct.unpack_from("<H", data, pe + 20)[0]
    optional = pe + 24
    magic = struct.unpack_from("<H", data, optional)[0]
    directories = optional + (112 if magic == 0x20B else 96)
    rva = struct.unpack_from("<I", data, directories + 2 * 8)[0]
    table = optional + optional_size
    for i in range(sections):
        _, virtual_size, virtual_address, raw_size, raw_pointer = struct.unpack_from("<8sIIII", data, table + 40 * i)
        if virtual_address <= rva < virtual_address + max(virtual_size, raw_size):
            base = raw_pointer + rva - virtual_address
            named, ids = struct.unpack_from("<HH", data, base + 12)
            entries = [struct.unpack_from("<I", data, base + 16 + 8 * j)[0] for j in range(named + ids)]
            return {entry for entry in entries if entry < 0x80000000}
    return set()


failed = False
for path in sys.argv[1:]:
    with open(path, "rb") as file:
        found = resource_types(file.read())
    missing = [NAMES[kind] for kind in REQUIRED if kind not in found]
    shown = ", ".join(NAMES.get(kind, str(kind)) for kind in sorted(found))
    print(f"{path.rsplit('/', 1)[-1]}: {shown}" + (f"; MISSING {', '.join(missing)}" if missing else ""))
    failed = failed or bool(missing)
sys.exit(1 if failed else 0)
