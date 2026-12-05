## 更新内容

- **两个紧邻的菜单栏按钮**：主图标与网速共用一个按钮；标志灯光使用独立原生按钮，单击直接打开灯光菜单。
- **灯光快捷控制**：默认显示灯光入口，可开关灯光、切换全部八种方案或打开详细设置。灯泡表示开关设置，右下角小图标表示当前方案。
- **更清晰的菜单栏图标**：采用原生字号与 1×、2×、3× 位图，避免低分辨率缓存被拉伸；网速读数去掉胶囊底色。
- **调试时的按键保护**：已安装应用与未打包调试程序共用单实例保护；连接调试器时暂停全局按键接管，避免断点阻塞监听。需要专门调试这些按键时可传入 `--allow-debug-key-events`。
- **可选虚拟声卡模式（实验性）**：在“设置 → 声音 → 软件音量模式”中切换，原有系统音频方式保留。当前虚拟模式支持 48 kHz 双声道；已在一台 macOS 27 Mac 上验证声音转发，并确认软件音量的 MyStatus 系统录音提示消失。

虚拟声卡需要单独点击安装并完成管理员授权，安装时音频会短暂中断。驱动采用临时签名，尚未公证；音乐律动等其他功能仍可能单独使用系统音频。未安装驱动时可继续使用原有系统音频模式。

## Changes

- Use two nearby native menu bar buttons for the main controls and logo light. Clicking the bulb opens its native menu directly.
- Switch between all eight light modes, toggle power, or open detailed settings. A filled/outlined bulb shows the power setting and a corner badge identifies the selected mode.
- Render icons at native 1×, 2× and 3× scales, avoid stretched low-resolution caches, and remove the network readout background.
- Share a single-instance guard across installed and debug launches. Pause keyboard interception while a debugger is attached; `--allow-debug-key-events` enables deliberate key testing.
- Retain system-audio software volume and add an optional experimental output-only virtual audio driver, currently stereo at 48 kHz. Sound forwarding and removal of the software-volume recording indicator were verified on one macOS 27 Mac.

The optional driver requires administrator authorization and briefly interrupts audio during installation. It is temporarily signed and not notarized. Other features, including music-responsive lighting, may still use system audio.

## Validation

267 main-app tests and 19 logo-light tests passed, including native-scale rendering and menu behavior. The installed build 86 executable matches the packaged ZIP; app signatures were verified. The published source build inputs match the locally tested application.

## Downloads

- `MyStatus-1.4.0.zip`：安装包 / App archive（build 86）。
- `MyStatus-1.4.0-source.zip`：完整源码 / Source archive。
- `MyStatus-1.4.0-SHA256SUMS.txt`：SHA-256 校验值 / Checksums。

Apple silicon · macOS 13 or later. Logo light requires compatible illuminated-logo hardware and macOS 14 or later; software volume requires macOS 14.2 or later. Liquid Glass requires macOS 26 or later. The app is signed ad hoc and is not notarized by Apple.
