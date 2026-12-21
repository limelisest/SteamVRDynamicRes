<div align="center">
  <img src="src/SteamVRDynamicRes.App/Assets/logo.png" width="84" height="84" alt="SteamVR DynamicRes Logo" />
  <h1>SteamVR DynamicRes</h1>
  <p><strong>按显卡 3D 占用率与帧率收益自动动态调节 SteamVR 渲染分辨率</strong></p>
  <p>
    <a href="README.md">English</a> &nbsp;|&nbsp;
    <strong>简体中文</strong> &nbsp;|&nbsp;
    <a href="README.ja.md">日本語</a>
  </p>
  <p>
    <a href="https://github.com/limelisest/SteamVRDynamicRes/releases">
      <img src="https://img.shields.io/github/v/release/limelisest/SteamVRDynamicRes?color=5ea2ff&label=Release" alt="Latest Release" />
    </a>
    <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-2b3344" alt="Windows x64" />
    <img src="https://img.shields.io/badge/Runtime-.NET%2010%20Desktop-512bd4" alt=".NET 10 Desktop" />
    <img src="https://img.shields.io/badge/GPU-NVIDIA%20%7C%20AMD%20%7C%20Intel-2d6a4f" alt="NVIDIA AMD Intel" />
  </p>
</div>

---

## 这是什么？

在使用单眼 4K 等高分辨率 VR 头显搭配中端显卡游玩 **VRChat** 等负载波动极大的游戏时，经常会遇到一个矛盾：

- 轻负载地图可以稳跑高分辨率，画面非常清晰；
- 一进入优化较差的地图或复杂光影/镜子场景，显卡瞬间吃满导致帧率暴跌；
- 而传统只盯「固定目标 FPS」的动态分辨率工具，在人多房 **CPU 瓶颈**（例如 CPU 跑 50 FPS、显卡实际只占 65%）时依然会强行拉低分辨率，导致画面变糊却换不到任何帧率提升。

**SteamVR DynamicRes** 采用 **显卡 3D 渲染占用率 + 帧率收益双判据** 控制：

- **显卡没满就死守画质**：CPU 瓶颈时绝不盲目降分辨率；
- **显卡吃满再阶梯救场**：持续超出降档阈值且低于目标帧率时逐步降低 SteamVR 渲染分辨率（VRChat 等支持运行时缩放的应用无需重启即可即时生效）；
- **过冲试探 + 无收益自动回弹**：遇到 CPU 或显存天花板导致连续降档也换不到帧率提升时，自动**回弹恢复到试探前的高分辨率**保画质，绝不白糊，也不会永久锁死；
- **空闲算力换清晰度**：离开重载场景或帧率达标且显卡有余量时，平滑拉回高分辨率。

---

## 界面预览

### 主界面（简化模式）
<p align="center">
  <img src="docs/images/zh/preview-simple.png" width="760" alt="主界面（简化模式）" />
</p>

### 高级模式与设置面板
<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/images/zh/preview-advanced.png" alt="高级模式" />
      <br />
      <sub><strong>高级模式</strong>（展开节奏与步长微调）</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/images/zh/preview-settings.png" alt="设置面板" />
      <br />
      <sub><strong>设置面板</strong>（语言切换、显卡检测、SteamVR 联动与保护）</sub>
    </td>
  </tr>
</table>

---

## 核心特性

- **三路显卡监控（全厂商支持）**：
  - **NVIDIA**：原生调用驱动 `nvml.dll`（3D 核心占用、显存、核心频率与功耗，独立于串流 NVENC 视频编码）；
  - **AMD**：原生调用驱动 `amdadlx64.dll`（ADLX，支持 RX 5000 / 6000 / 7000 / 9000 独显与 Ryzen 核显，读 3D 占用、显存、频率与功耗）；
  - **通用模式（Intel / 兜底）**：使用 Windows 原生 PDH 3D 引擎计数器 + DXGI 显卡 LUID 精确匹配，不依赖特定显卡驱动。
  - 默认 `自动` 模式会根据你选择的显卡自动匹配最佳后端。
- **实时单眼像素联动**：未连接 SteamVR 时显示百分比；连上 SteamVR 后，当前分辨率与最低/最高分辨率会自动附加真实单眼渲染像素（如 `30% · 1880*1880`），拖动时实时换算。
- **一体化拖拽参数条**：所有数值项支持 **按住左右拖动改值**（按住 `Shift` 精细微调）、**直接点击输入数字**，改动即时生效并自动保存。
- **SteamVR 生命周期联动**：
  - 支持 **跟随 SteamVR 自动启动**，并采用动态清单路径同步——即使后续把程序文件夹移动到别的位置，下次连接 SteamVR 也会自动清理旧路径并修复新启动路径；
  - 支持 **随 SteamVR 启动自动隐藏到托盘**、**跟随 SteamVR 退出自动关闭**；
  - 首次修改分辨率前自动备份原 SteamVR 设置，**退出或点击「还原」自动恢复**，不会把 SteamVR 永久锁在低分辨率。

---

## 快速开始

### 1. 运行要求
- **系统**：Windows 10 / 11 (64 位)
- **运行时**：需要安装 **[.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)**（发布包不含运行时，体积仅约 660 KB）
- **兼容游戏**：支持运行中实时响应 SteamVR `supersampleScale` 变化的应用（如 **VRChat**、Resonite、ChilloutVR 等）

### 2. 下载与运行
1. 前往 [**Releases**](https://github.com/limelisest/SteamVRDynamicRes/releases) 下载最新的 `SteamVRDynamicRes-vX.X.X-win-x64.zip`。
2. 解压到任意固定目录，双击运行 `SteamVRDynamicRes.exe`。
3. 正常启动 **SteamVR** 和 **VRChat**，工具会在后台自动连接（未运行 SteamVR 时静默等待，不会主动拉起 SteamVR）。

### 3. 日常操作技巧
- **改数值**：鼠标放在任意参数条上**按住左右拖动**即可平滑调值；拖动时按住 `Shift` 键进入精细微调；**直接单击**可键盘输入纯数字（`Enter` 确认，`Esc` 取消）。
- **快捷按钮**：左上信息区提供 `100%`（快速拉满测试）和 `还原`（立刻恢复接管前的 SteamVR 原始设置）。
- **后台常驻**：点击右下角 `托盘` 隐藏到右下角系统托盘，双击托盘图标恢复主窗口；建议在「设置」中开启 **跟随 SteamVR 自动启动** 与 **随 SteamVR 启动时隐藏到托盘**。
- **VRChat 搭配建议**：单眼高分头显本身像素密度很高，建议在 VRChat 画面设置中关闭或降低 **MSAA（如 2x 或关闭）**，把 GPU 算力留给有效分辨率和帧率。

---

## 参数说明

### 1. 核心参数（简化模式）

<table>
  <thead>
    <tr>
      <th align="left" width="130">参数</th>
      <th align="center" width="88">默认</th>
      <th align="left">说明</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>目标帧率</strong></td>
      <td align="center"><code>60FPS</code></td>
      <td>满意帧率线。实际帧率达标时不再降分辨率；设为 <code>0</code> 表示忽略帧率，纯按 GPU 占用调节。</td>
    </tr>
    <tr>
      <td><strong>降档阈值</strong></td>
      <td align="center"><code>90%</code></td>
      <td>触发降档的 GPU 3D 占用上限。平滑占用持续超该值且低于目标帧率时开始降档。</td>
    </tr>
    <tr>
      <td><strong>停降阈值</strong></td>
      <td align="center"><code>80%</code></td>
      <td>停止降档的缓冲线。降档会持续到 GPU 占用 ≤ 该值才停，之后需再次持续超「降档阈值」才继续降。</td>
    </tr>
    <tr>
      <td><strong>回升阈值</strong></td>
      <td align="center"><code>65%</code></td>
      <td>允许恢复画质的 GPU 占用线。低于上限且持续低于该值（或帧率达标且有余量）时缓慢拉回。</td>
    </tr>
    <tr>
      <td><strong>最低分辨率</strong></td>
      <td align="center"><code>50%</code></td>
      <td>清晰度兜底下限，避免菜单文字发糊；连上 SteamVR 后实时显示对应单眼像素。</td>
    </tr>
    <tr>
      <td><strong>最高分辨率</strong></td>
      <td align="center"><code>100%</code></td>
      <td>分辨率上限；负载空闲回升与切图自动恢复均以此值为目标。</td>
    </tr>
  </tbody>
</table>

### 2. 节奏与步长（高级模式）

在右侧顶部切换为 **`高级`** 模式后可见：

<table>
  <thead>
    <tr>
      <th align="left" width="130">参数</th>
      <th align="center" width="88">默认</th>
      <th align="left">说明</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>停升阈值</strong></td>
      <td align="center"><code>78%</code></td>
      <td>回升刹车线。回升过程中 GPU 占用超过该值立即停升，防止来回抖动。</td>
    </tr>
    <tr>
      <td><strong>降档等待</strong></td>
      <td align="center"><code>3.0s</code></td>
      <td>GPU 持续高于「降档阈值」的观察时间，用来过滤加载模型和转头瞬时尖峰。</td>
    </tr>
    <tr>
      <td><strong>回升等待</strong></td>
      <td align="center"><code>8.0s</code></td>
      <td>GPU 持续低于「回升阈值」的观察时间，避免短暂低负载导致频繁升降。</td>
    </tr>
    <tr>
      <td><strong>重载步长</strong></td>
      <td align="center"><code>8%</code></td>
      <td>GPU 严重满载（≥ 97%）时每次下降的幅度，用于烂优化地图快速救场。</td>
    </tr>
    <tr>
      <td><strong>轻载步长</strong></td>
      <td align="center"><code>4%</code></td>
      <td>GPU 轻度超载（降档阈值 ~ 96%）时每次下降的幅度，调节更平滑。</td>
    </tr>
    <tr>
      <td><strong>回升步长</strong></td>
      <td align="center"><code>5%</code></td>
      <td>负载空闲后每次回升的分辨率幅度。</td>
    </tr>
    <tr>
      <td><strong>切换冷却</strong></td>
      <td align="center"><code>2.0s</code></td>
      <td>每次调整分辨率后的稳定等待时间，等游戏完成画幅调整后再重新采样。</td>
    </tr>
    <tr>
      <td><strong>回升间隔</strong></td>
      <td align="center"><code>5.0s</code></td>
      <td>连续回升阶段每两步之间的时间间隔。</td>
    </tr>
    <tr>
      <td><strong>平滑窗口</strong></td>
      <td align="center"><code>2.5s</code></td>
      <td>GPU 3D 占用率的滑动平均窗口时长，用于滤除单帧波动噪声。</td>
    </tr>
  </tbody>
</table>

### 3. 设置项（右下角「设置」）

#### 界面与硬件
<table>
  <thead>
    <tr>
      <th align="left" width="210">选项</th>
      <th align="left">说明</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>语言</strong></td>
      <td>支持 <code>自动 (跟随系统)</code> / <code>English</code> / <code>简体中文</code> / <code>日本語</code>，无需重启实时切换全界面与托盘。</td>
    </tr>
    <tr>
      <td><strong>目标显卡</strong></td>
      <td>选择要监控的物理显卡（与首页显卡下拉框同步，按 LUID 持久化）。</td>
    </tr>
    <tr>
      <td><strong>检测方式</strong></td>
      <td><code>自动</code>（按显卡选 NVML / ADLX / 通用）、<code>NVIDIA (NVML)</code>、<code>AMD (ADLX)</code>、<code>通用 (Windows PDH)</code>。</td>
    </tr>
    <tr>
      <td><strong>应用过滤</strong></td>
      <td>留空对所有 VR 游戏生效；填入关键词或 AppID（如 <code>438100</code>）仅对匹配应用生效。</td>
    </tr>
  </tbody>
</table>

#### SteamVR 联动
<table>
  <thead>
    <tr>
      <th align="left" width="210">选项</th>
      <th align="left">说明</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>跟随 SteamVR 自动启动</strong></td>
      <td>通过官方 OpenVR 清单注册随 SteamVR 启动；移动程序目录后会自动清理旧路径并更新。</td>
    </tr>
    <tr>
      <td><strong>随 SteamVR 启动时隐藏到托盘</strong></td>
      <td>由 SteamVR 拉起时静默进入托盘，不弹出主窗口。</td>
    </tr>
    <tr>
      <td><strong>跟随 SteamVR 退出自动关闭</strong></td>
      <td>SteamVR 退出时自动关闭本程序（并按设置还原分辨率）。</td>
    </tr>
  </tbody>
</table>

#### 调节与保护
<table>
  <thead>
    <tr>
      <th align="left" width="210">选项</th>
      <th align="left">说明</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>防低频误降 (NVML)</strong></td>
      <td>识别显卡节能低频状态，避免「低频虚高占用 → 越降越低频」死循环。</td>
    </tr>
    <tr>
      <td><strong>无帧数收益自动回弹画质</strong></td>
      <td>连续试探降 2 档后若无 FPS 提升或 GPU 帧时间明显缩短，自动回弹至试探前的高分辨率，15 秒后（或帧率继续下降/切图时）自动重探。</td>
    </tr>
    <tr>
      <td><strong>切图后恢复最高分辨率</strong></td>
      <td>检测到地图加载过场结束后，立即恢复至「最高分辨率」开局。</td>
    </tr>
    <tr>
      <td><strong>仅在游戏运行时生效</strong></td>
      <td>仅在有 VR 场景应用运行时调节，纯 SteamVR 空闲环境不动分辨率。</td>
    </tr>
    <tr>
      <td><strong>退出时还原 SteamVR 原分辨率</strong></td>
      <td>退出时自动还原接管前的 SteamVR <code>supersampleScale</code> 与手动覆盖开关。</td>
    </tr>
  </tbody>
</table>

---

## 从源码构建（开发者）

环境要求：`.NET 10 SDK`（Windows x64），无任何第三方 NuGet 依赖。

```powershell
# 运行 14 项单元测试与硬件监控实测 + 隔离测试环境冒烟验证（输出到 runtime-test/）
.\build-test.ps1

# 部署/更新本地常驻运行包（输出到 runtime/，自动保留个人 config.json 与自启清单）
.\deploy-local.ps1

# 打包干净的对外分发包（输出到 dist/，不含 .NET 运行时与个人配置）
.\build-dist.ps1
```
