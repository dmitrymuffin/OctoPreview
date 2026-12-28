# The installer's two pictures, cut from the mark's artwork.
#
#   python tools/installer-art.py <the mark, 2000 x 2000, with real transparency>
#
# The artwork is not in the repository; the owner keeps it (see tools/icons.py). Written into installer/art:
#
#   side-*.bmp    the tall picture on the installer's last page: the octopus's head and the crab on the program's
#                 own window colour, the arms running off both edges like every other crop of the mark;
#   corner-*.bmp  the small square in the top right corner of every other page: the icon's crop on the page's white.
#
# Each in the sizes Inno Setup picks from by the screen's scale (100, 150 and 200 % and between), as plain bmp:
# that is the one format every version of it reads.
import os, sys
from PIL import Image

WINDOW = (21, 23, 27)             # Ui.Window
PAGE = (255, 255, 255)
TALL = (560, 30, 1440, 1715)      # 164 : 314, the head in the upper half
WIDE = (320, 70, 1680, 1430)      # the icon's crop (tools/icons.py)
SIDES = [(164, 314), (246, 471), (328, 628)]
CORNERS = [55, 83, 110, 138, 165]

mark = Image.open(sys.argv[1]).convert('RGBA')
if mark.size != (2000, 2000): sys.exit(f'the mark is {mark.size}, the crops are measured for 2000 x 2000')
art = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'installer', 'art')
os.makedirs(art, exist_ok=True)

def on(colour, box, size):
    cut = mark.crop(box).resize(size, Image.LANCZOS)
    ground = Image.new('RGBA', size, colour + (255,))
    ground.alpha_composite(cut)
    return ground.convert('RGB')

for width, height in SIDES:
    on(WINDOW, TALL, (width, height)).save(os.path.join(art, f'side-{width}.bmp'))
for size in CORNERS:
    on(PAGE, WIDE, (size, size)).save(os.path.join(art, f'corner-{size}.bmp'))
print('installer pictures written to', os.path.normpath(art))
