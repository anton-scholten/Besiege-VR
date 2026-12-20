#!/bin/bash
#
# Builds the mod's logo: Logo.png (2160 x 2160, repository root) and
# BesiegeVR/Resources/icon.png (512 x 512, the README's thumbnail).
#
#   Scout.jpg (repository root, 2160 x 2160), zoomed in 15 %, darker at the top and bottom
#   Besiege's own title logo at the top: its letters and side ornaments, taken from the game
#   "VR" at the bottom in Passion One (one of the game's fonts), worn like the title's letters:
#     each letter a few pixels out of square, slanted trims on the flat ends, a cut through
#     each letter (the V's lower left corner off, the R from between its legs up to the top
#     left), the title's own dust specks; the title's two ornaments either side of it
#
# Needs, in ~/.cache:
#   besiege-vr-logo/texture-TitleScreenTitle{Besiege,Details}-2048x1024.png: dumped from the
#     game with the test command `texture ~TitleScreenTitle` (docs/TESTING.md), then moved there
#   besiege-social-card/passion.ttf: made by Besiege-Modding-AI-notes/tools/social-card.sh
# ImageMagick 6 (convert).
set -euo pipefail
REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
SRC="$HOME/.cache/besiege-vr-logo"
FONT="$HOME/.cache/besiege-social-card/passion.ttf"
LETTERS="$SRC/texture-TitleScreenTitleBesiege-2048x1024.png"
DETAILS="$SRC/texture-TitleScreenTitleDetails-2048x1024.png"
for f in "$LETTERS" "$DETAILS" "$FONT" "$REPO/Scout.jpg"; do [ -f "$f" ] || { echo "missing $f" >&2; exit 1; }; done
T=$(mktemp -d); trap 'rm -rf "$T"' EXIT; cd "$T"
TINT='#B0E2E5'   # the title's tint in the game (SiegeTitleWhite2), measured
LOGOW=2040       # the title logo's width on the 2160 picture
VRH=440          # "VR"'s height

# The title logo, tinted; at 1880 wide for the dust, at LOGOW for the picture.
convert "$LETTERS" "$DETAILS" -composite -trim +repage -fill $TINT -colorize 100 title.png
convert title.png -resize 1880x title-1880.png
convert title.png -resize ${LOGOW}x logo.png

# Its two ornaments apart, at the logo's scale, cropped to what they draw (faint stray pixels
# round the left one made its box taller, and it sat high).
convert "$DETAILS" -trim +repage -fill $TINT -colorize 100 det.png
DW=$(python3 -c "print(int(702 * $LOGOW / 1405))")
convert det.png -crop 50%x100% +repage -resize ${DW}x deco-%d.png
for i in 0:L 1:R; do n=${i%%:*}; side=${i##*:}
    box=$(convert deco-$n.png -alpha extract -threshold 50% -format "%@" info:)
    convert deco-$n.png -crop $box +repage deco-$side.png
done

# The title's dust: holes inside its letters (closing the letters fills them; small pieces
# only, so the cuts between letters stay out; inside the eroded letters, so corners do not).
convert title-1880.png -alpha extract -threshold 50% la.png
convert la.png -morphology Close Disk:6 lc.png
convert lc.png la.png -compose difference -composite -threshold 50% holes0.png
convert holes0.png -define connected-components:area-threshold=120 -define connected-components:mean-color=true -connected-components 8 big.png
convert holes0.png big.png -compose difference -composite -threshold 50% holes.png
convert lc.png -morphology Erode Disk:2 le.png
convert holes.png le.png -compose multiply -composite -threshold 50% specks.png

# "VR" at 621 x 348 (Passion One at 560 points), each letter skewed a little out of square.
convert -background none -fill white -font "$FONT" -pointsize 560 label:VR -trim +repage vr0.png
read W H < <(identify -format "%w %h\n" vr0.png)
convert specks.png -crop 621x300+320+20 +repage \( specks.png -crop 621x300+941+20 +repage \) \
    -compose lighten -composite -resize ${W}x${H}! -threshold 40% -negate dust.png
convert vr0.png -crop 338x348+0+0 +repage -virtual-pixel transparent -background none \
    -distort Perspective '0,0 6,4  338,0 334,0  0,348 0,348  338,348 330,343' v.png
convert vr0.png -crop 283x348+338+0 +repage -virtual-pixel transparent -background none \
    -distort Perspective '0,0 3,0  283,0 283,6  0,348 0,341  283,348 277,348' r.png
convert -size ${W}x${H} xc:none v.png -geometry +0+0 -composite r.png -geometry +338+0 -composite \
    -alpha extract -threshold 50% vr-mask.png
# Slanted trims on the flat ends: the V's arm tops, the R's stem and leg bottoms.
convert -size ${W}x${H} xc:white -fill black \
    -draw "polygon 0,-1 170,-1 170,4 0,9" -draw "polygon 180,-1 335,-1 335,8 180,2" \
    -draw "polygon 338,349 470,349 470,341 338,346" -draw "polygon 520,349 625,349 625,343 520,349" trims.png
# The cuts, 15 px, through the whole letter. The V's lower right corner off (mirrored about the
# V's middle, x = 156), and its left arm's top in two, at 30 degrees from the horizontal, from the
# outer edge 40 px down to the notch, ending where the notch is still wider than the cut. The R's a band up through the stem
# to the top left whose upper edge ends exactly where the legs join (the top of the gap between
# them, (452-460, 227) here), closed off inside the gap, so no end shows.
convert -size ${W}x${H} xc:white -stroke black -strokewidth 15 -draw "line 292,240 162,380" \
    -draw "line -10,26 152,119.5" \
    -stroke none -fill black -draw "polygon 460,227 334,67.6 322.2,76.9 452,241 456,245" cuts.png
convert vr-mask.png trims.png -compose multiply -composite cuts.png -compose multiply -composite \
    dust.png -compose multiply -composite -resize x$VRH vr-alpha.png
read W H < <(identify -format "%w %h\n" vr-alpha.png)
convert -size ${W}x${H} xc:$TINT vr-alpha.png -alpha off -compose copy_opacity -composite vr.png

# "VR" between the ornaments, each centred on the letters' height.
read DW DH < <(identify -format "%w %h\n" deco-L.png); GAP=60
convert -size $((W + 2 * DW + 2 * GAP))x${H} xc:none deco-L.png -geometry +0+$(((H - DH) / 2)) -composite \
    vr.png -geometry +$((DW + GAP))+0 -composite \
    deco-R.png -geometry +$((DW + GAP + W + GAP))+$(((H - DH) / 2)) -composite vr-group.png

for x in logo vr-group; do convert $x.png -background black -shadow 75x20+0+8 sh-$x.png; done
convert "$REPO/Scout.jpg" -gravity center -crop 1878x1878+0+0 +repage -resize 2160x2160 \
    \( -size 2160x650 gradient:'rgba(0,0,0,0.5)'-'rgba(0,0,0,0)' \) -gravity north -compose over -composite \
    \( -size 2160x820 gradient:'rgba(0,0,0,0)'-'rgba(0,0,0,0.6)' \) -gravity south -composite \
    sh-logo.png -gravity north -geometry +0+60 -composite logo.png -gravity north -geometry +0+100 -composite \
    sh-vr-group.png -gravity south -geometry +0+40 -composite vr-group.png -gravity south -geometry +0+90 -composite \
    "$REPO/Logo.png"
convert "$REPO/Logo.png" -resize 512x512 -strip "$REPO/BesiegeVR/Resources/icon.png"
echo "$REPO/Logo.png, $REPO/BesiegeVR/Resources/icon.png"
