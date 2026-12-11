"""像用户一样看屏幕：定时抓整块桌面（Game 窗口在里面），存图 + 出数字。

为什么要抓桌面而不是 ScreenCapture/OnGUI 计数：那些"检测手段"和用户看到的画面
不是一回事（实测 ScreenCapture 里连 depth=0 的 IMGUI 都没有）。抓屏 = 人眼看到的东西。

用法:
  python tools/diag/screen-snap.py <outdir> <count> <interval_sec>
输出:
  <outdir>/shot_00.png ...  + <outdir>/summary.csv + 控制台表格
判断口径:
  brightness  平均亮度 0~1，<0.06 视为黑幕
  red_px      血条红（r>150, g<90, b<90）像素数
  red_box     这些像素的包围盒 (x,y,w,h)，用来确认它在左上角
"""
import os
import sys
import time
import csv
from PIL import ImageGrab
import numpy as np

outdir = sys.argv[1] if len(sys.argv) > 1 else "Logs/shots"
count = int(sys.argv[2]) if len(sys.argv) > 2 else 40
interval = float(sys.argv[3]) if len(sys.argv) > 3 else 1.0

os.makedirs(outdir, exist_ok=True)
rows = []

for i in range(count):
    t0 = time.time()
    try:
        img = ImageGrab.grab()
    except Exception as e:  # 桌面锁定时会抛
        print(f"shot {i:02d}: grab failed {type(e).__name__} {e}")
        rows.append([i, 0, 0, 0, "", "grab_fail"])
        time.sleep(interval)
        continue

    path = os.path.join(outdir, f"shot_{i:02d}.png")
    img.save(path)

    a = np.asarray(img.convert("RGB")).astype(np.int16)
    brightness = float(a.mean()) / 255.0
    r, g, b = a[:, :, 0], a[:, :, 1], a[:, :, 2]
    red = (r > 150) & (g < 90) & (b < 90)
    red_px = int(red.sum())
    box = ""
    if red_px > 50:
        ys, xs = np.nonzero(red)
        box = f"{xs.min()},{ys.min()},{xs.max()-xs.min()+1},{ys.max()-ys.min()+1}"
    rows.append([i, round(brightness, 4), red_px, int(red_px > 500), box, "ok"])

    dt = time.time() - t0
    print(f"shot {i:02d} bright={brightness:.3f} red_px={red_px:6d} box={box} ({dt:.2f}s)")
    time.sleep(max(0.0, interval - dt))

with open(os.path.join(outdir, "summary.csv"), "w", newline="", encoding="utf-8") as f:
    w = csv.writer(f)
    w.writerow(["idx", "brightness", "red_px", "has_bar", "red_box", "state"])
    w.writerows(rows)
print("done ->", os.path.join(outdir, "summary.csv"))
