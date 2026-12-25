<div align="center">
  <img src="./Resources/1.png" width="150" alt="OmenSuperHub Logo">
  <h1 align="center">OmenSuperHub</h1>
</div>

<div align="center">
  <a href="https://github.com/breadeding/OmenSuperHub/releases/latest"><img src="https://img.shields.io/github/release/breadeding/OmenSuperHub?label=latest&logo=github&style=for-the-badge" alt="GitHub Releases"></a>
  <a href="https://github.com/breadeding/OmenSuperHub/stargazers"><img src="https://img.shields.io/github/stars/breadeding/OmenSuperHub.svg?logo=github&style=for-the-badge" alt="GitHub stars"></a>
  <a href="https://github.com/breadeding/OmenSuperHub/releases"><img src="https://img.shields.io/github/downloads/breadeding/OmenSuperHub/total.svg?logo=github&style=for-the-badge" alt="GitHub Releases"></a>
  <div><br></div>

  **惠普暗影精灵笔记本第三方控制台**

  简体中文 | [繁體中文](README.zh-TW.md) | [English](README.EN.md)
</div>

# 分支修改内容

清屎，清一大堆屎，让性能控制工具不要偷吃性能，也不要啥都想干瞎抢活干

为了新显卡驱动的性能控制大概只能如此，但相较于 [v1.9.18.0](https://github.com/breadeding/OmenSuperHub/releases/tag/v1.9.18.0) 还是会掉性能，还在找原因

我都不知道该不该给上游提点意见，自从引入 LLM 辅助开发以来这都写的啥玩意啊，是给人类用的东西吗，还不如用 OGH 了

然后既然已经不想往上游提交了，直接再多删点暗影精灵 9 用不上的功能，比如键盘灯控制

也懒得自己管提交信息了，让 LLM 自己拉去吧

更新：恭喜上游搞出的垃圾给 Gemini 都骗了，说这是它的问题它没处理好，结果上游修了

### 当前分支相对上游的改动清单

- **已移除功能**：键盘与灯条灯效（含 `McuSDK2.dll`）、CPU 降电压 / Intel XTU / IccMax（含 `IntelXTUSDK.dll` 等 XTU 依赖）、GPU 超频 / 锁频 / 最大帧率 / DB 驱动替换、托盘滚轮切换预设与全局鼠标钩子、深色模式主题系统、CPU/GPU 频率监控、独立 `--hwmonitor` 子进程、UI emoji 与冗余 mock 测试
- **核心改进与修复**：双风扇独立曲线编辑与控制、统一串行硬件调度器 / EC WMI 总线锁 / 固件保活与原生 WMI 故障恢复、原生 NVAPI/NVML 会话串行化与失效采样隔离、限流轮转日志、浮窗 GDI 资源缓存、无 XTU 依赖的平台 SKU/配置加载、跨会话显式 ACL 交接与跨 UIPI 的 `TaskbarCreated` 托盘恢复

关于OmenSuperHub
=
本程序主要功能包括伪装 OGH (Omen Gaming Hub)、风扇控制、功率控制，Omen 键自定义以及温度/功率监控

* 升级说明：旧版 DB 解锁对系统驱动的修改不会随功能移除而自动还原。如需恢复系统默认驱动状态，请重新安装官方 NVIDIA 显卡驱动。

OmenSuperHub 实现了惠普暗夜精灵（HP OMEN）系列的控制软件 OGH 的大多数有用功能，但不连接网络，且没有广告、壁纸等无用功能

* 使用前需确保已安装随附的 PawnIO 驱动，否则无法获取 CPU 数据

* 程序设计主要基于暗影精灵 9 Intel 笔记本（i9-13900HX + 4060），不保证能在所有平台正常运行

* 主要支持暗影精灵7及以后的机型，目前最新机型为 HyperX 暗影精灵 Max (2026)，不支持暗影精灵6及以前的机型

* 在不支持的机型上使用可能出现无法读取数据、蓝屏或其他后果

* 为了避免功能冲突，启动前应关闭`OmenCommandCenterBackground`进程或卸载 OGH

* 在任务栏可查看信息或右键菜单切换模式，不会因退出OGH而锁功耗

* 要长时间使用本程序替代OGH，请关闭OGH自启动并开启OSH自启

* 在右键菜单“关于OSH”中可查看更多说明

* 运行`OmenSuperHub清理脚本.bat`可清空OmenSuperHub的所有配置

链接
=
* **@GeographicCone**的 [OmenMon](https://github.com/OmenMon/OmenMon)

* **@GeographicCone**的 [OmenHwCtl](https://github.com/GeographicCone/OmenHwCtl)

这两个项目是本项目的主要灵感来源，作者不仅给出了交互命令，还给出了探索OGH交互的方法，可惜的是缺少对较新机型的支持且已经停止更新，可能无法脱离OGH运行。

本项目通过 [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) 获取CPU和GPU数据。

本项目通过 [TaskScheduler](https://github.com/dahall/TaskScheduler) 创建任务计划程序实现自启功能。

免责声明
=
本程序不属于HP或Omen，品牌名称仅供参考，本程序与硬件交互，可能具有潜在危险或破坏性，使用者自行承担使用本程序的所有后果。

<div><br></div>

<div align="center">

[![Star History Chart](https://api.star-history.com/svg?repos=breadeding/OmenSuperHub&type=Date)](https://www.star-history.com/#breadeding/OmenSuperHub&Date)

</div>
