"""Creates installer wizard bitmaps from the NILCE logo. Run: python3 scripts/make_installer_art.py"""
from PIL import Image, ImageDraw
import os
NAVY = (24, 40, 62)
logo = Image.open("src/Nilce.App/Assets/nilce-logo.png").convert("RGBA")
os.makedirs("installer/art", exist_ok=True)

side = Image.new("RGB", (328, 628), NAVY)  # 2x of 164x314 for high DPI
l = logo.resize((200, 200), Image.LANCZOS)
side.paste(l, (64, 90), l)
d = ImageDraw.Draw(side)
d.rectangle((0, 600, 328, 628), fill=(49, 92, 231))
side.save("installer/art/wizard-large.bmp")

small = Image.new("RGB", (110, 116), NAVY)
s = logo.resize((92, 92), Image.LANCZOS)
small.paste(s, (9, 12), s)
small.save("installer/art/wizard-small.bmp")
print("ok")
