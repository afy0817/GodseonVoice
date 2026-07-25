"""
Material Symbols Outlined 아이콘 폰트를 이 앱이 실제로 쓰는 글리프만 남기고 줄인다.

Google 이 배포하는 원본은 가변 폰트에 6,591 글리프가 들어 있어 10 MB 가 넘는데,
이 앱은 65 개만 쓴다. 저장소와 배포 실행 파일을 그만큼 가볍게 하려고 줄여서 넣는다.

두 단계로 간다.
 1) 가변 축(FILL · GRAD · opsz · wght)을 기본값에 고정해 정적 폰트로 만든다.
    WPF 는 OpenType 가변 축을 적용하지 않고 기본 인스턴스만 그리므로 화면에 보이는 모양은 같고,
    gvar · fvar · avar · STAT · HVAR 이 통째로 빠진다(용량의 대부분).
 2) Infrastructure/MaterialSymbols.cs 에 적힌 코드포인트만 남긴다.
    아이콘은 리거처가 아니라 코드포인트로 그리므로 GSUB 리거처도 필요 없다.

마지막에 원본의 기본 인스턴스와 결과물의 글리프 외곽선을 좌표 단위로 대조해
「모양이 바뀌지 않았다」를 실제로 확인한다. 하나라도 어긋나면 종료 코드 1 로 실패한다.

사용법
    pip install fonttools
    python tools/subset-icon-font.py <원본.ttf>

원본 가변 폰트는 여기서 받는다.
    https://github.com/google/material-design-icons
    (variablefont/MaterialSymbolsOutlined[FILL,GRAD,opsz,wght].ttf)

이미 줄여 놓은 폰트를 입력으로 주면 가변 축이 없어서 실패한다 — 의도된 동작이다.

Material Symbols 는 Copyright Google LLC · Apache License 2.0 이다.
이 스크립트가 만드는 파일은 원본을 수정한 것이므로 Apache-2.0 조항 4(b) 에 따라
THIRD-PARTY-NOTICES.md 에 수정 사실을 밝혀 두었다.
"""

import re
import sys
from pathlib import Path

from fontTools import subset
from fontTools.pens.recordingPen import RecordingPen
from fontTools.ttLib import TTFont
from fontTools.varLib import instancer

ROOT = Path(__file__).resolve().parent.parent
FONT = ROOT / "src/GodseonVoice/Assets/Fonts/MaterialSymbolsOutlined.ttf"
MAP = ROOT / "src/GodseonVoice/Infrastructure/MaterialSymbols.cs"


def codepoints_from_map() -> list:
    """MaterialSymbols.cs 의 이름 → 코드포인트 표에서 코드포인트만 뽑는다."""
    text = MAP.read_text(encoding="utf-8")
    found = re.findall(r'\["[a-z0-9_]+"\]\s*=\s*"\\u([0-9a-fA-F]{4})"', text)
    if not found:
        sys.exit(f"코드포인트를 찾지 못했다: {MAP}")
    return sorted({int(c, 16) for c in found})


def main() -> int:
    if len(sys.argv) < 2:
        sys.exit(__doc__.strip())
    src = Path(sys.argv[1])

    cps = codepoints_from_map()
    print(f"{MAP.name} 에서 코드포인트 {len(cps)}개를 읽었다")

    var = TTFont(src)
    if "fvar" not in var:
        sys.exit(f"가변 폰트가 아니다(이미 줄인 파일일 수 있다): {src}")

    pins = {a.axisTag: a.defaultValue for a in var["fvar"].axes}
    print("축 고정:", ", ".join(f"{k}={v}" for k, v in pins.items()))
    static = instancer.instantiateVariableFont(var, pins, inplace=False, updateFontNames=False)

    opts = subset.Options()
    opts.layout_features = []       # 리거처 불필요 — 코드포인트로 그린다
    opts.name_IDs = ["*"]           # 패밀리 이름이 남아야 XAML 의 #Material Symbols Outlined 가 맞는다
    opts.name_legacy = True
    opts.name_languages = ["*"]
    opts.notdef_outline = True
    opts.recalc_bounds = True
    opts.drop_tables = ["STAT"]     # 정적 폰트에는 의미 없음

    sub = subset.Subsetter(options=opts)
    sub.populate(unicodes=cps)
    sub.subset(static)

    before = src.stat().st_size
    static.save(FONT)
    after = FONT.stat().st_size

    # ── 검증: 원본 기본 인스턴스와 외곽선이 같은가 ────────────────────
    ref = instancer.instantiateVariableFont(TTFont(src), pins, inplace=False, updateFontNames=False)
    ref_gs, ref_cmap = ref.getGlyphSet(), ref.getBestCmap()
    out = TTFont(FONT)
    out_gs, out_cmap = out.getGlyphSet(), out.getBestCmap()

    missing, differ, metrics_bad = [], [], False
    for cp in cps:
        if cp not in out_cmap:
            missing.append(cp)
            continue
        a, b = RecordingPen(), RecordingPen()
        ref_gs[ref_cmap[cp]].draw(a)
        out_gs[out_cmap[cp]].draw(b)
        if a.value != b.value:
            differ.append(cp)

    print()
    print(f"  코드포인트 존재  : {len(cps) - len(missing)} / {len(cps)}")
    print(f"  외곽선 완전 일치 : {len(cps) - len(missing) - len(differ)} / {len(cps)}")
    print(f"  패밀리 이름      : {out['name'].getDebugName(1)}")
    print(f"  가변 축          : {'있음(문제!)' if 'fvar' in out else '없음(정적)'}")
    print(f"  용량             : {before:,} → {after:,} 바이트 ({(before - after) / before:.1%} 감소)")

    # 수직 지표가 달라지면 아이콘이 줄에서 위아래로 밀린다.
    for tag, attrs in (("head", ["unitsPerEm"]),
                       ("hhea", ["ascender", "descender", "lineGap"]),
                       ("OS/2", ["sTypoAscender", "sTypoDescender", "usWinAscent", "usWinDescent"])):
        for at in attrs:
            o, n = getattr(ref[tag], at), getattr(out[tag], at)
            if o != n:
                print(f"  !! {tag}.{at} 가 달라졌다: {o} → {n}")
                metrics_bad = True

    if missing:
        print("  !! 빠진 코드포인트:", " ".join(f"U+{c:04X}" for c in missing))
    if differ:
        print("  !! 모양이 달라진 코드포인트:", " ".join(f"U+{c:04X}" for c in differ))
    if missing or differ or metrics_bad:
        return 1

    print()
    print("이상 없음.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
