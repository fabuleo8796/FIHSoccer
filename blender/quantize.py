"""Shrinks a .glb for embedding: positions become 16-bit, normals 8-bit, UVs 16-bit, indices 16-bit where they fit.
Each quantized accessor keeps how to undo it in its extras ({"qo": offset, "qs": scale}: value = raw * qs + qo, raw
being the normalized integer, -1..1 or 0..1). The integers are stored so gzip packs them well ("layout": "planes"):
one component after the other, 16-bit ones as a plane of low bytes then a plane of high bytes, and with "delta" each
value is the difference from the previous one (mod 2^16). Models.cs reads all this back (it's not standard glTF any
more, only the mod reads these files). Images are kept as they are.

    python quantize.py in.glb out.glb      (or quantize.run(data) -> bytes from Blender)
"""
import json
import struct
import sys

import numpy as np

CT_SIZE = {5120: 1, 5121: 1, 5122: 2, 5123: 2, 5125: 4, 5126: 4}
NP = {5120: np.int8, 5121: np.uint8, 5122: np.int16, 5123: np.uint16, 5125: np.uint32, 5126: np.float32}
COMPS = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}


def read_glb(data):
    assert struct.unpack_from("<I", data, 0)[0] == 0x46546C67, "not a glb"
    pos, js, binc = 12, None, b""
    while pos + 8 <= len(data):
        ln, typ = struct.unpack_from("<II", data, pos)
        chunk = data[pos + 8:pos + 8 + ln]
        if typ == 0x4E4F534A:
            js = json.loads(chunk.decode("utf-8"))
        elif typ == 0x004E4942:
            binc = bytes(chunk)
        pos += 8 + ln
    return js, binc


def write_glb(js, binc):
    jb = json.dumps(js, separators=(",", ":")).encode("utf-8")
    jb += b" " * ((4 - len(jb) % 4) % 4)
    binc += b"\0" * ((4 - len(binc) % 4) % 4)
    total = 12 + 8 + len(jb) + 8 + len(binc)
    out = struct.pack("<III", 0x46546C67, 2, total)
    out += struct.pack("<II", len(jb), 0x4E4F534A) + jb
    out += struct.pack("<II", len(binc), 0x004E4942) + binc
    return out


def accessor_array(js, binc, a):
    bv = js["bufferViews"][a["bufferView"]]
    ct, n, comps = a["componentType"], a["count"], COMPS[a["type"]]
    size = CT_SIZE[ct]
    off = bv.get("byteOffset", 0) + a.get("byteOffset", 0)
    stride = bv.get("byteStride", 0) or size * comps
    raw = np.frombuffer(binc, dtype=np.uint8, count=stride * (n - 1) + size * comps, offset=off)
    out = np.empty((n, comps), dtype=NP[ct])
    for c in range(comps):
        idx = np.arange(n) * stride + c * size
        col = np.stack([raw[idx + b] for b in range(size)], axis=1).copy().view(NP[ct]).reshape(n)
        out[:, c] = col
    return out


def planes(q, delta):
    """(n, comps) integers -> component planes (16-bit: low bytes, then high bytes), optionally delta coded."""
    qt = np.ascontiguousarray(q.T)
    if qt.dtype.itemsize == 1:
        return qt.tobytes()
    u = qt.view(np.uint16).astype(np.int64)
    if delta:
        u = np.diff(u, axis=1, prepend=0) % 65536
    u = u.astype(np.uint16)
    out = bytearray()
    for row in u:
        out += (row & 255).astype(np.uint8).tobytes()
        out += (row >> 8).astype(np.uint8).tobytes()
    return bytes(out)


def run(data):
    js, binc = read_glb(data)
    roles = {}
    for mesh in js.get("meshes", []):
        for prim in mesh["primitives"]:
            for name, ai in prim["attributes"].items():
                roles[ai] = name
            if "indices" in prim:
                roles[prim["indices"]] = "INDICES"
    new_bin = bytearray()
    new_views = []

    def add_view(blob, target=None):
        while len(new_bin) % 4:
            new_bin.append(0)
        v = {"buffer": 0, "byteOffset": len(new_bin), "byteLength": len(blob)}
        if target:
            v["target"] = target
        new_bin.extend(blob)
        new_views.append(v)
        return len(new_views) - 1

    for img in js.get("images", []):
        if "bufferView" in img:
            bv = js["bufferViews"][img["bufferView"]]
            off = bv.get("byteOffset", 0)
            img["bufferView"] = add_view(binc[off:off + bv["byteLength"]])

    for ai, a in enumerate(js.get("accessors", [])):
        if "bufferView" not in a or "sparse" in a:
            raise ValueError("unsupported accessor %d" % ai)
        arr = accessor_array(js, binc, a)
        role = roles.get(ai, "")
        ct = a["componentType"]
        if role == "POSITION" and ct == 5126:
            lo, hi = arr.min(axis=0).astype(np.float64), arr.max(axis=0).astype(np.float64)
            ctr, half = (lo + hi) / 2, np.maximum((hi - lo) / 2, 1e-6)
            q = np.clip(np.round((arr - ctr) / half * 32767), -32767, 32767).astype(np.int16)
            a.update(componentType=5122, normalized=True, extras={"qo": ctr.tolist(), "qs": half.tolist(), "layout": "planes", "delta": True})
            a.pop("min", None); a.pop("max", None)
            a["bufferView"] = add_view(planes(q, True), 34962)
        elif role == "NORMAL" and ct == 5126:
            q = np.clip(np.round(arr * 127), -127, 127).astype(np.int8)
            a.update(componentType=5120, normalized=True, extras={"layout": "planes"})
            a.pop("min", None); a.pop("max", None)
            a["bufferView"] = add_view(planes(q, False), 34962)
        elif role.startswith("TEXCOORD") and ct == 5126:
            lo, hi = arr.min(axis=0).astype(np.float64), arr.max(axis=0).astype(np.float64)
            span = np.maximum(hi - lo, 1e-6)
            q = np.clip(np.round((arr - lo) / span * 65535), 0, 65535).astype(np.uint16)
            a.update(componentType=5123, normalized=True, extras={"qo": lo.tolist(), "qs": span.tolist(), "layout": "planes", "delta": True})
            a.pop("min", None); a.pop("max", None)
            a["bufferView"] = add_view(planes(q, True), 34962)
        elif role == "INDICES" and ct in (5123, 5125) and arr.max() < 65536:
            a["componentType"] = 5123
            a["extras"] = {"layout": "planes", "delta": True}
            a["bufferView"] = add_view(planes(arr.astype(np.uint16), True), 34963)
        else:
            a["bufferView"] = add_view(arr.tobytes(), 34963 if role == "INDICES" else 34962)
        a.pop("byteOffset", None)

    js["bufferViews"] = new_views
    js["buffers"] = [{"byteLength": len(new_bin)}]
    return write_glb(js, bytes(new_bin))


if __name__ == "__main__":
    src, dst = sys.argv[1], sys.argv[2]
    out = run(open(src, "rb").read())
    open(dst, "wb").write(out)
    print(src, "->", dst, len(out))
