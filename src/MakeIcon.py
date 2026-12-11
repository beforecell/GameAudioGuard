from pathlib import Path
from PIL import Image, ImageDraw

master = Image.new("RGBA", (512, 512))
d = ImageDraw.Draw(master)
d.rounded_rectangle((25, 25, 487, 487), radius=115, fill="#20344B", outline="#637A92", width=9)
white = "#F6FAFF"
d.arc((115, 106, 397, 389), 180, 360, fill=white, width=29)
d.line((129, 246, 129, 303), fill=white, width=29)
d.line((383, 246, 383, 303), fill=white, width=29)
d.rounded_rectangle((104, 255, 173, 369), radius=24, fill="#AFD8FB")
d.rounded_rectangle((339, 255, 408, 369), radius=24, fill="#AFD8FB")
d.rounded_rectangle((212, 344, 232, 384), radius=10, fill=white)
d.rounded_rectangle((246, 330, 266, 398), radius=10, fill=white)
d.rounded_rectangle((280, 344, 300, 384), radius=10, fill=white)
master = master.resize((256, 256), Image.Resampling.LANCZOS)
master.save(Path(__file__).with_name("GameAudioGuard.ico"),
            sizes=[(n, n) for n in (16, 20, 24, 32, 40, 48, 64, 128, 256)])
