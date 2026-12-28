# The program's icons, cut from the mark's artwork.
#
#   python tools/icons.py <the mark, 2000 x 2000, with real transparency>
#
# The artwork is not in the repository; the owner keeps it. Every icon is a crop of it that runs to the edge of
# the square, no margin: the octopus's head and the crab. The small sizes (up to 32) are cut closer, so that the
# face is still a face in the tray; the large ones show more of the crab and the arms.
#
# Written: Assets/octopreview.ico (the exe and the installer), octopreview-on-dark.ico and octopreview-on-light.ico
# (the window and the tray, by the shell's theme - Branding.cs), and a 512 px png of each. The mark carries its own
# black line and cream edge and reads on both a dark and a light taskbar, so the two are the same picture.
import os, sys
from PIL import Image, ImageFilter

WIDE = (320, 70, 1680, 1430)      # head, the upper arms, most of the crab
CLOSE = (420, 80, 1580, 1240)     # head and the crab's claws
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]

mark = Image.open(sys.argv[1]).convert('RGBA')
if mark.size != (2000, 2000): sys.exit(f'the mark is {mark.size}, the crops are measured for 2000 x 2000')
assets = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'src', 'OctoPreview', 'Assets')

def cut(size):
    im = mark.crop(CLOSE if size <= 32 else WIDE).resize((size, size), Image.LANCZOS)
    return im.filter(ImageFilter.UnsharpMask(radius=0.6, percent=60, threshold=0)) if size <= 48 else im

pictures = [cut(s) for s in SIZES]
for name in ('octopreview', 'octopreview-on-dark', 'octopreview-on-light'):
    pictures[-1].save(os.path.join(assets, name + '.ico'), format='ICO', sizes=[(s, s) for s in SIZES], append_images=pictures[:-1])
    cut(512).save(os.path.join(assets, name + '.png'))
print('icons written to', os.path.normpath(assets))
