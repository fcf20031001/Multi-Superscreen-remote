# Apollo Dual SuperScreen — 双虚拟超级屏低延迟远程桌面套件

基于 **Apollo（SudoVDA 虚拟显示器 + NVENC/硬件编码）** 与 **Moonlight Qt 便携版** 封装的一键式 **双屏异显超低延迟 Windows 远程桌面控制套件**，解决传统远程软件仅单屏/高延迟/切不出虚拟主屏/远控时主机物理显示器亮屏隐私泄露等痛点。

---

## 核心特性

1. **双独立虚拟超级屏（`SuperScreen 1` + `SuperScreen 2`）**
   - 被控端通过系统服务 `ApolloService`（端口 `47989`）与交互会话守护进程 `Apollo2Host.exe`（端口 `48989`）运行双 Apollo 实例。
   - 自动驱动 `SudoVDA` 虚拟显示器，支持将两块虚拟屏分别投送到控制端笔记本与外接显示器 / 平板拓展屏（如 iQOO Pad6 Pro 等），各屏独立调节分辨率、帧率、码率、编码（HEVC / H.264 / AV1）。
2. **智能隐私屏与物理显示器保护（端口 `48995` + `privacy_toggle.py`）**
   - 远控连接后自动通过 DDC/CI + Windows `SetDisplayConfig` 关闭主机物理显示器，并将虚拟超级屏 1 自动设为主显示器 `(0,0)`、虚拟超级屏 2 紧邻对齐——**新开窗口、游戏与任务栏直接显示在远控画面内**，不会弹到看不见的物理屏。
   - 断开远控后自动恢复主机原有物理多屏拓扑与位置布局，也可随时通过顶部悬浮胶囊或控制面板一键切换。
3. **顶部半透明悬浮胶囊 HUD（UU远程 / SuperDesk 风格）**
   - 每个远控全屏窗口顶部附带可拖拽的半透明状态胶囊，实时显示分辨率、刷新率与 Tailscale/内网 ICMP 延迟，展开抽屉即可一键隐藏/恢复主机物理屏或断开单屏。
4. **控制端一键配对与全自动权限修复**
   - `ApolloDualLauncher.exe` 自动检测本地多屏（支持 `SystemEvents.DisplaySettingsChanged` 拓展屏热插拔自动识别）。
   - 一键完成两个 Apollo 实例的 4 位 PIN 码配对，并自动调用 `/api/clients/update` 授予鼠标、键盘、手柄与虚拟显示器完整控制权限。
   - 内置 **Tailscale P2P 直连 vs DERP 中继检测**：若未打通 P2P 直连，启动前主动预警，避免高码率塞满中继导致几秒内 `会话已终止 (-1)`。
5. **附带清理维护脚本**
   - `清理托盘死图标.bat`：无需重启 Explorer 即可清除 Windows 托盘残影图标。
   - `彻底卸载ToDesk和向日葵(管理员).bat`：彻底清理旧远控残留虚拟显示/HID 驱动与服务。

---

## 目录结构

```text
Multi-Superscreen-remote/
├── download_deps.ps1                         # 从官方 GitHub Releases 下载 Apollo 与 Moonlight 便携包
├── 一键安装并启动Apollo双超级屏(管理员).bat     # 被控端一键安装/配置/启动入口
├── 切换隐私屏(关闭或恢复物理屏).bat            # 被控端本地手动切换物理屏开关
├── 清理托盘死图标.bat                         # 清理 Windows 系统托盘失效残影图标
├── 彻底卸载ToDesk和向日葵(管理员).bat            # 清理冲突旧远控驱动与后台服务
├── host/
│   ├── setup_apollo_dual.ps1                 # 被控端部署脚本（装驱动/写双配置/放行防火墙/拉起双实例）
│   ├── Apollo2Host.cs                        # 实例 2 守护进程 + HTTP 48995 隐私屏控制接口
│   ├── privacy_toggle.py                     # 虚拟屏/物理屏切换与布局对齐控制脚本
│   ├── display_manager.py                    # Win32 DisplayConfig / DDC-CI / DXGI 底层显示管理器
│   ├── apollo1.conf / apollo2.conf           # 实例 1 (47989) 与实例 2 (48989) 配置模板
│   ├── apps1.json / apps2.json               # SuperScreen 1 / SuperScreen 2 应用配置
│   ├── clean_tray.ps1                        # 托盘图标清理脚本
│   └── uninstall_todesk_sunlogin.ps1         # ToDesk / 向日葵深度卸载脚本
└── client/
    ├── Launcher.cs                           # 控制端启动器（.NET 4.8 WinForms 单文件源码，含悬浮胶囊 HUD）
    └── build_and_deploy.ps1                  # 控制端编译 / 本地打包便携版 / SSH 远程部署脚本
```

---

## 环境要求

- **操作系统**：Windows 10 / Windows 11（64 位）
- **被控端**：
  - 独立显卡（NVIDIA GTX 10 系及以上推荐，支持 NVENC 硬件编码）或支持硬件编码的核显
  - Python 3.10+（用于 `privacy_toggle.py` 隐私屏自动控制；安装时请勾选 Add to PATH 或标准路径安装）
  - 内置 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`（Windows 10/11 自带 .NET Framework 4.8）
- **控制端**：Windows 10 / 11（自带 .NET Framework 4.8）
- **异地组网（可选，推荐）**：[Tailscale](https://tailscale.com/)（用于跨公网 P2P 打洞直连）

---

## 快速开始

### 1. 下载第三方核心依赖（Apollo 与 Moonlight）
在项目根目录打开 PowerShell 运行（或自行将 `Apollo-0.4.6.exe` 和 `MoonlightPortable-x64-6.2.0.zip` 放入 `downloads/` 目录）：
```powershell
powershell -ExecutionPolicy Bypass -File .\download_deps.ps1
```

### 2. 被控端安装与启动
右键 **以管理员身份运行** 项目根目录下的：
```text
一键安装并启动Apollo双超级屏(管理员).bat
```
首次运行会提示设置 **Apollo Web 后台与隐私屏控制密码**（直接回车默认 `apollo1234`，保存在 `C:\ProgramData\ApolloDual\control_token.txt`），随后脚本会自动完成：
1. 安装 Apollo v0.4.6 与 `SudoVDA` 虚拟显示器驱动；
2. 自动识别本机显卡并写入实例 1（`47989`）与实例 2（`48989`）配置；
3. 放行 Windows 防火墙 `TCP/UDP 47984-48010, 48984-49010` 及本地控制端口 `48995`；
4. 编译并拉起 `ApolloService`（系统服务）与 `ApolloInstance2`（计划任务交互会话）。

> 若后续托盘误退出主实例，仅需在管理员终端执行 `net start ApolloService` 或重新以管理员身份运行一键启动脚本即可。

### 3. 控制端编译与打包
在任意装有 Windows .NET 4.8 的机器上运行：
```powershell
# 仅生成便携版客户端文件夹到 dist_client\ApolloDual_Client\（可直接拷到控制端笔记本）
powershell -ExecutionPolicy Bypass -File .\client\build_and_deploy.ps1 -PackageLocal

# 或通过 OpenSSH 直接编译并部署到远端控制端电脑
powershell -ExecutionPolicy Bypass -File .\client\build_and_deploy.ps1 -Target "用户名@控制端IP" -RemoteBase "D:\ApolloDual"
```

### 4. 控制端配对与开启双屏远控
1. 打开控制端 `ApolloDualLauncher.exe`（远程部署会自动在桌面生成 **`Apollo双超级屏远控`** 快捷方式）。
2. 填入 **被控端 Tailscale IP / 局域网 IP** 及安装时设置的 **Apollo 账号密码**。
3. 首次连接点击 **「一键配对双实例」** 完成两个实例的 PIN 码配对与全权限下发。
4. 为 **超级屏 1** 和 **超级屏 2** 分别指定控制端本地显示器（接了平板/外接扩展屏时先用 `Win+P` 切到「扩展」再点「🔄 刷新屏数」），点击 **「🚀 一键开启双超级屏远控」**。

---

## 常用远控热键（Moonlight 原生）

- `Ctrl + Alt + Shift + Q`：断开当前远控窗口
- `Ctrl + Alt + Shift + M`：切换 **桌面绝对鼠标 ↔ FPS 相对鼠标**
- `Ctrl + Alt + Shift + S`：开关右上角性能与延迟统计浮窗
- `Ctrl + Alt + Shift + Z`：释放 / 重新锁定键鼠回本地控制端
- `Ctrl + Alt + Shift + X`：切换全屏 / 窗口模式

---

## Tailscale 异地串流排查建议

1. **避免代理/TUN 劫持 Tailscale**：若被控端开启了 Clash / FlClash 等代理的 **TUN（虚拟网卡）** 或全局模式，请在 `路由排除地址 (route-exclude-address)` 中放行 `100.64.0.0/10`、`fd7a:115c:a1e0::/48`，并将 `*.tailscale.com`、`*.tailscale.io`、`*.ts.net` 加入直连规则，否则 Tailscale 会被拉去海外中继或无法连接 DERP。
2. **防止「会话已终止 (-1)」**：高码率（25~80 Mbps）需要 Tailscale 处于 **P2P 直连** 状态；若路由器未开 UPnP 或处于双层 NAT 导致退回公共 DERP 中继，中继高丢包会导致 Moonlight 几秒内断连。建议至少一端路由器开启 UPnP、避免双层 NAT，或尽量开启 IPv6。

---

## 致谢

- [ClassicOldSong/Apollo](https://github.com/ClassicOldSong/Apollo)（Sunshine 分支与 SudoVDA 虚拟显示器）
- [moonlight-stream/moonlight-qt](https://github.com/moonlight-stream/moonlight-qt)
