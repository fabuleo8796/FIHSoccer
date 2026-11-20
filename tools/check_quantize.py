"""Decodes quantized .glb files the way Models.cs does and compares them with the originals (max error per attribute).

    python tools/check_quantize.py models/ball.glb
"""
import gzip
import os
import sys

import numpy as np

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "blender"))
import quantize as Q  # noqa: E402


def decode(js, binc, a):
    """Mirror of Models.cs: raw integers (planes / delta), then normalized, then qo/qs."""
    ct, n, comps = a["componentType"], a["count"], Q.COMPS[a["type"]]
    bv = js["bufferViews"][a["bufferView"]]
    view = binc[bv.get("byteOffset", 0):bv.get("byteOffset", 0) + bv["byteLength"]]
    ex = a.get("extras", {})
    if ct == 5126:
        return Q.accessor_array(js, binc, a).astype(np.float64)
    raw = np.zeros((n, comps), np.int64)
    if ex.get("layout") == "planes":
        p = 0
        for c in range(comps):
            if Q.CT_SIZE[ct] == 1:
                col = np.frombuffer(view, np.uint8, n, p).astype(np.int64)
                if ct == 5120:
                    col = np.where(col > 127, col - 256, col)
                p += n
            else:
                lo = np.frombuffer(view, np.uint8, n, p).astype(np.int64)
                hi = np.frombuffer(view, np.uint8, n, p + n).astype(np.int64)
                u = lo | (hi << 8)
                if ex.get("delta"):
                    u = np.cumsum(u) % 65536
                col = np.where(u > 32767, u - 65536, u) if ct == 5122 else u
                p += 2 * n
            raw[:, c] = col
    else:
        raw = Q.accessor_array(js, binc, a).astype(np.int64)
    v = raw.astype(np.float64)
    if a.get("normalized"):
        v = {5122: np.maximum(-1, v / 32767), 5123: v / 65535, 5121: v / 255, 5120: np.maximum(-1, v / 127)}[ct]
    if "qs" in ex:
        v = v * np.array(ex["qs"]) + np.array(ex["qo"])
    return v


def main(path):
    data = open(path, "rb").read()
    js0, b0 = Q.read_glb(data)
    js1, b1 = Q.read_glb(Q.run(data))
    worst = {}
    for i, (a0, a1) in enumerate(zip(js0["accessors"], js1["accessors"])):
        x0 = Q.accessor_array(js0, b0, a0).astype(np.float64)
        x1 = decode(js1, b1, a1)
        err = float(np.abs(x0 - x1).max()) if x0.size else 0.0
        key = a1["componentType"]
        worst[key] = max(worst.get(key, 0.0), err)
    print(os.path.basename(path), {k: round(v, 5) for k, v in worst.items()},
          "gz", len(gzip.compress(data, 9)) // 1024, "->", len(gzip.compress(Q.run(data), 9)) // 1024, "KB")


if __name__ == "__main__":
    for p in sys.argv[1:]:
        main(p)
