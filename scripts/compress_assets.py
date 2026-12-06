"""Compress oversized embedded textures inside PoBox GLB models and convert crowd WAV to OGG.

Preserves all mesh geometry, bone hierarchies, skin weights, animations, and Unity `.meta` GUIDs.
"""

from __future__ import annotations

import argparse
import io
import json
import struct
import subprocess
from pathlib import Path
import imageio_ffmpeg
from PIL import Image

GLB_MAGIC = 0x46546C67
JSON_CHUNK = 0x4E4F534A
BIN_CHUNK = 0x004E4942

TARGET_GLBS = [
    Path("Assets/_Project/Environments/Models/Kim.glb"),
    Path("Assets/_Project/Environments/Models/Trump.glb"),
    Path("Assets/_Project/Environments/Models/Zombie.glb"),
]
CROWD_WAV = Path("Assets/_Project/Environments/Audio/Real/A_crowdBed.wav")
CROWD_OGG = Path("Assets/_Project/Environments/Audio/Real/A_crowdBed.ogg")


def _pad4(data: bytes, fill: bytes = b"\x00") -> bytes:
    rem = len(data) % 4
    return data if rem == 0 else data + fill * (4 - rem)


def _normal_image_indices(gltf: dict) -> set[int]:
    """Return image indices used as normal maps or non-albedo linear maps that need PNG precision."""
    protected: set[int] = set()
    textures = gltf.get("textures", [])

    def mark(tex_info: dict | None) -> None:
        if not isinstance(tex_info, dict):
            return
        idx = tex_info.get("index")
        if isinstance(idx, int) and 0 <= idx < len(textures):
            src = textures[idx].get("source")
            if isinstance(src, int):
                protected.add(src)

    for mat in gltf.get("materials", []):
        mark(mat.get("normalTexture"))
        pbr = mat.get("pbrMetallicRoughness", {})
        mark(pbr.get("metallicRoughnessTexture"))
        mark(mat.get("occlusionTexture"))
    return protected


def _has_meaningful_alpha(img: Image.Image) -> bool:
    if img.mode in ("RGBA", "LA") or (img.mode == "P" and "transparency" in img.info):
        alpha = img.convert("RGBA").getchannel("A")
        lo, _ = alpha.getextrema()
        return lo < 252
    return False


def compress_glb(path: Path, max_dim: int = 1024, jpeg_quality: int = 86, dry_run: bool = False) -> tuple[int, int]:
    raw = path.read_bytes()
    orig_size = len(raw)
    magic, version, _total_len = struct.unpack_from("<III", raw, 0)
    if magic != GLB_MAGIC or version != 2:
        raise ValueError(f"{path} is not a valid glTF 2.0 binary (.glb)")

    offset = 12
    json_len, json_type = struct.unpack_from("<II", raw, offset)
    if json_type != JSON_CHUNK:
        raise ValueError(f"{path}: expected JSON chunk first")
    gltf = json.loads(raw[offset + 8 : offset + 8 + json_len].decode("utf-8"))
    offset += 8 + json_len

    bin_len, bin_type = struct.unpack_from("<II", raw, offset)
    if bin_type != BIN_CHUNK:
        raise ValueError(f"{path}: expected BIN chunk second")
    bin_data = raw[offset + 8 : offset + 8 + bin_len]

    images = gltf.get("images", [])
    bvs = gltf.get("bufferViews", [])
    protected = _normal_image_indices(gltf)

    # Map bufferView index -> replacement bytes for embedded images
    bv_image_map: dict[int, int] = {}
    for img_idx, img_meta in enumerate(images):
        bv_idx = img_meta.get("bufferView")
        if isinstance(bv_idx, int):
            bv_image_map[bv_idx] = img_idx

    replacements: dict[int, bytes] = {}
    for bv_idx, img_idx in bv_image_map.items():
        bv = bvs[bv_idx]
        start = bv.get("byteOffset", 0)
        length = bv["byteLength"]
        img_bytes = bin_data[start : start + length]
        im = Image.open(io.BytesIO(img_bytes))
        w, h = im.size
        needs_png = (img_idx in protected) or _has_meaningful_alpha(im)

        if max(w, h) > max_dim:
            scale = max_dim / max(w, h)
            new_size = (max(1, int(round(w * scale))), max(1, int(round(h * scale))))
            im = im.resize(new_size, Image.Resampling.LANCZOS)

        buf = io.BytesIO()
        if needs_png:
            im.save(buf, format="PNG", optimize=True)
            new_mime = "image/png"
        else:
            im.convert("RGB").save(buf, format="JPEG", quality=jpeg_quality, optimize=True, progressive=False)
            new_mime = "image/jpeg"

        new_bytes = buf.getvalue()
        if len(new_bytes) < length:
            replacements[bv_idx] = new_bytes
            images[img_idx]["mimeType"] = new_mime
            print(
                f"  {path.name} img[{img_idx}]: {w}x{h} -> {im.size[0]}x{im.size[1]} "
                f"({length / 1024:.0f} KB -> {len(new_bytes) / 1024:.0f} KB, {new_mime})"
            )
        else:
            print(f"  {path.name} img[{img_idx}]: kept original ({w}x{h}, {length / 1024:.0f} KB)")

    # Rebuild BIN chunk preserving every bufferView's exact non-image payload
    new_bin = bytearray()
    for bv_idx, bv in enumerate(bvs):
        if bv.get("buffer", 0) != 0:
            continue
        while len(new_bin) % 4 != 0:
            new_bin.append(0)
        new_offset = len(new_bin)
        if bv_idx in replacements:
            payload = replacements[bv_idx]
        else:
            old_offset = bv.get("byteOffset", 0)
            payload = bin_data[old_offset : old_offset + bv["byteLength"]]
        new_bin.extend(payload)
        bv["byteOffset"] = new_offset
        bv["byteLength"] = len(payload)

    new_bin_padded = _pad4(bytes(new_bin), b"\x00")
    gltf["buffers"][0]["byteLength"] = len(new_bin_padded)

    new_json_bytes = _pad4(json.dumps(gltf, separators=(",", ":")).encode("utf-8"), b" ")
    total_len = 12 + 8 + len(new_json_bytes) + 8 + len(new_bin_padded)
    out_bytes = (
        struct.pack("<III", GLB_MAGIC, 2, total_len)
        + struct.pack("<II", len(new_json_bytes), JSON_CHUNK)
        + new_json_bytes
        + struct.pack("<II", len(new_bin_padded), BIN_CHUNK)
        + new_bin_padded
    )

    if not dry_run and len(out_bytes) < orig_size:
        path.write_bytes(out_bytes)
    return orig_size, len(out_bytes)


def convert_crowd_wav_to_ogg(root: Path, dry_run: bool = False) -> tuple[int, int]:
    wav_path = root / CROWD_WAV
    ogg_path = root / CROWD_OGG
    if not wav_path.exists():
        if ogg_path.exists():
            sz = ogg_path.stat().st_size
            print(f"Crowd audio already converted: {ogg_path.name} ({sz / 1024:.1f} KB)")
            return sz, sz
        raise FileNotFoundError(wav_path)

    orig_size = wav_path.stat().st_size
    if dry_run:
        print(f"Crowd audio (dry-run): {wav_path.name} ({orig_size / 1024:.0f} KB) -> {ogg_path.name}")
        return orig_size, int(orig_size * 0.11)

    exe = imageio_ffmpeg.get_ffmpeg_exe()
    subprocess.run(
        [exe, "-y", "-i", str(wav_path), "-c:a", "libvorbis", "-q:a", "5", str(ogg_path)],
        check=True,
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
    )
    new_size = ogg_path.stat().st_size
    print(f"Crowd audio: {wav_path.name} ({orig_size / 1024:.0f} KB) -> {ogg_path.name} ({new_size / 1024:.0f} KB)")
    wav_meta = wav_path.with_suffix(".wav.meta")
    ogg_meta = ogg_path.with_suffix(".ogg.meta")
    if wav_meta.exists() and not ogg_meta.exists():
        wav_meta.rename(ogg_meta)
    wav_path.unlink()
    return orig_size, new_size


def main() -> None:
    parser = argparse.ArgumentParser(description="Compress oversized PoBox GLB textures and crowd audio.")
    parser.add_argument("--dry-run", action="store_true", help="Report savings without modifying files.")
    parser.add_argument("--max-dim", type=int, default=1024, help="Maximum texture dimension in pixels.")
    parser.add_argument("--quality", type=int, default=86, help="JPEG quality for opaque textures.")
    args = parser.parse_args()

    root = Path(__file__).resolve().parents[1]
    total_before = 0
    total_after = 0
    for rel in TARGET_GLBS:
        full = root / rel
        if not full.exists():
            continue
        before, after = compress_glb(full, max_dim=args.max_dim, jpeg_quality=args.quality, dry_run=args.dry_run)
        total_before += before
        total_after += after
        print(f"  => {rel.name}: {before / (1024 * 1024):.2f} MB -> {after / (1024 * 1024):.2f} MB")

    w_before, w_after = convert_crowd_wav_to_ogg(root, dry_run=args.dry_run)
    total_before += w_before
    total_after += w_after
    saved_mb = (total_before - total_after) / (1024 * 1024)
    mode = "DRY-RUN" if args.dry_run else "APPLIED"
    print(
        f"[{mode}] Total: {total_before / (1024 * 1024):.2f} MB -> "
        f"{total_after / (1024 * 1024):.2f} MB (saved {saved_mb:.2f} MB)"
    )


if __name__ == "__main__":
    main()
