# 游戏音频守护 · Game Audio Guard

Windows 11 x64 托盘工具，为《绝地潜兵 2》守护已配对的经典蓝牙立体声耳机。

## 下载与使用

在 [Releases](../../releases) 下载 Windows x64 发行包，解压并打开 `GameAudioGuard.exe`。选择自己的蓝牙耳机，再启用后台监测。可以在设置中开启登录自启动。

当游戏启动时，程序先读取选定耳机的免提电话服务状态。服务已关闭时跳过；若开启，则依次关闭服务、确认关闭、断开蓝牙音频、确认断开、重连立体声音频。退出游戏后保持免提服务的当前状态，下次启动游戏时重新检查。

发行包尚未做数字签名，需要能管理蓝牙服务及登录任务的管理员账户。仅支持经典蓝牙 A2DP 立体声，能否执行断开和重连取决于设备驱动。关闭免提服务会停用耳机的蓝牙麦克风。

## 构建

在 Windows PowerShell 中执行：

```powershell
powershell -NoProfile -File .\src\Build.ps1
```

生成的程序位于 `src/bin/GameAudioGuard.exe`。
## 界面

新版提供浅色、深色及跟随系统主题，以及系统托盘、运行日志和 DPI 缩放支持。以下为 1.1.0 在 4K 屏幕、150% 缩放下的实拍。

| 浅色 | 深色 |
| --- | --- |
| ![浅色界面](docs/screenshots/light.png) | ![深色界面](docs/screenshots/dark.png) |
