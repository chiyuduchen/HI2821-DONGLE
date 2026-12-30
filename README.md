# BS21 星闪 USB HID 通用适配器

用一个 USB 接收器管理多个星闪 SLE 外设。固件负责发现、连接和解析输入，Windows 11 通过标准 USB HID 接收鼠标与键盘报告。Windows 面板用于管理设备，完成配对后可以退出。面板不依赖旁置配置文件，运行需要系统的 .NET Framework 和 WinForms。

**接手先读 [开发历程与接手指南](docs/DEVELOPMENT.md)**，然后按下文复现构建。调试时查 [USB 管理协议](docs/PROTOCOL.md) 和 [测试、烧录与排障](docs/TESTING.md)。

| 目标 | 固件与构建目标 | 已有证据 |
|---|---|---|
| BS21 / Hi2821，512 KiB | [v13](firmware/bs21/) · `standard-bs21-n1100` | 历史版在实机上使用过 VXE V3 NK3。当前去预置版已重新构建、离线验证，待上板 |
| BS21E / Hi2821E，1 MiB | [v14E](firmware/bs21e/) · `standard-bs21e-1100e` | 已构建并做离线验证，尚未确认实机从 UART 整包启动 |
| Windows 11 | [面板 v1.4](panel/) · `BS21Panel.exe` | 支持扫描、添加、暂停、重连、取消配对、设备详情、输入权限与运行日志 |

固件有 4 个槽位。实机曾用同一只鼠标的两个设备 ID 验证占槽和切换。两鼠两键同时输入已有主机模拟覆盖，仍需多台独立外设验证。新设备必须在面板里明确添加。成功订阅后默认放行键盘和鼠标两类输入，**只添加可信设备**，需要时右键限制权限。

## 从源码开始

这是一个源码交接包。发布目录不含 SDK、工具链、厂商库和真实设备名单。只改面板可以跳过 SDK，直接在本目录的 Windows PowerShell 中执行下方命令。

```powershell
.\tools\build-panel.ps1 -Out ..\panel-out
```

生成 `../panel-out/BS21Panel.exe`。自行选择一个独立的输出目录，重复编译会更新同名文件。

### 准备固件输入

下列链接指向历史构建使用的上游项目。分支可能移动，重打 ZIP 也可能改变哈希。优先找相同归档，缺少历史版本时向上游申请。不要通过删除脚本校验来兼容其他版本。

| 资料 | 用于 | 如何核对 |
|---|---|---|
| [HiSpark/fbb_bs2x 旧仓](https://gitee.com/HiSpark/fbb_bs2x) · [迁移仓](https://gitcode.com/HiSpark/fbb_bs2x) | 两种芯片 | 历史 Gitee 快照，README 对应 BS2X 1.0.17，内嵌版本串 1.0.700。使用含 `build.py` 的 `src`。没有可靠的提交号，以 [六库指纹](sdk/wireless.json) 和对应配置文件哈希核对 |
| [Im-eks-dev/bs2x_sdk](https://github.com/Im-eks-dev/bs2x_sdk/tree/a14b06ac857b699334356aeb78a73ba7c59ed5b4) | 仅 BS21 | 基于 BS2X 1.0.15，历史分支 `bs2x_1.10.15/v2.0`。脚本读取 ZIP 原件，提交 `a14b06ac857b699334356aeb78a73ba7c59ed5b4` |
| [MiraHikari/nearlink-firmwares](https://github.com/MiraHikari/nearlink-firmwares) | 仅 BS21 | `slekeyboard/bs21_all_in_one_dongle1.fwpkg`。只提取 loaderboot、Flashboot A/B。应用、NV 和分区表由本地构建提供 |

两份 BS21 专用输入的 SHA-256 如下，文件可按示例重命名。

```text
c42d0d5ff09c2d11cf71ec6b2ec606b0a5760e05ca49c209294f84bd3ed3d8b5  eks.zip
0e2a03bb343e449447c54a7e7b09ded7b84a45ded159c3eea999e641077ec5ad  bs21_all_in_one_dongle1.fwpkg
```

### Windows x64 复现步骤

在短英文、无空格的工作路径解压。以下命令从本 README 所在目录执行。旁边建立 `inputs`，将旧版 SDK 的 `src` 目录放在 `../inputs/gitee/src`，两份 BS21 专用输入直接放在 `../inputs`。仅构建 BS21E 时只需旧版 SDK。使用可信来源的 SDK，构建会执行其自带程序。

1. 使用 Python 3.12（验证环境为 3.12.16）和随 SDK 提供的 Windows RISC-V GCC。Python 依赖版本见 [requirements.txt](requirements.txt)。下面用独立环境将编译命令加入当前终端的 PATH。

```powershell
python -m venv ../env
$env:Path = (Resolve-Path ../env/Scripts).Path + ';' + $env:Path
python -m pip install -r requirements.txt
python --version
cmake --version
ninja --version
```

2. 按芯片选择一组命令。准备脚本仅读取输入，创建全新 SDK 副本。每条命令成功后再执行下一条，切换目录后记得返回。失败重试请换一个空闲的输出路径并同步修改后续命令。

**BS21 512 KiB**

```powershell
python tools/prepare.py bs21 --gitee ../inputs/gitee/src --eks ../inputs/eks.zip --boot ../inputs/bs21_all_in_one_dongle1.fwpkg --out ../work13
Push-Location ../work13
python build.py standard-bs21-n1100 -ninja -j8
Pop-Location
python tools/verify.py bs21 ../work13
```

**BS21E 1 MiB**

```powershell
python tools/prepare.py bs21e --gitee ../inputs/gitee/src --out ../work14
Push-Location ../work14
python build.py standard-bs21e-1100e -ninja -j8
Pop-Location
python tools/verify.py bs21e ../work14
```

3. 用 Zig 0.13.0 的 `zig cc` 和 Windows .NET Framework 4.x 的 `csc.exe` 做离线回归。下例假设 Zig 已加到 PATH，或把 `-Zig` 的值改为可执行文件路径。只执行已准备的目标。

```powershell
.\tools\test.ps1 -Chip bs21  -Sdk ../work13 -Zig zig.exe
.\tools\test.ps1 -Chip bs21e -Sdk ../work14 -Zig zig.exe
```

测试结果在工作副本 `output/host-<芯片>` 内。脚本不刷写硬件。烧录文件路径、风险和验收顺序见 [测试指南](docs/TESTING.md)。

## 维护与分享

- 在 `firmware/` 和 `panel/` 修改源码。`prepare.py` 会**复制**文件，修改原目录后需同步到工作副本再构建，交付前用新目录复现。不要仅修改 SDK 输出目录。
- 只分享本目录中审核过的文件。`SHA256SUMS` 供核对本次快照，后续修改后需重新生成。不要提交实际广播地址、配对数据、电脑路径、原始日志或截图。VXE V3 NK3 是保留的商品型号，测试地址为模拟值。
- 本包没有代替维护者指定开源许可证。正式发布前请明确自有代码授权，核对 SDK 差异、第三方代码片段、无线库及参考引导的许可与署名要求。未包含第三方整包，也没有授予其再分发权。
