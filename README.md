<div align="center">
  <img src="src/SteamVRDynamicRes.App/Assets/logo.png" width="84" height="84" alt="SteamVR DynamicRes Logo" />
  <h1>SteamVR DynamicRes</h1>
  <p><strong>Dynamic SteamVR render resolution controller driven by GPU 3D occupancy &amp; framerate gain</strong></p>
  <p>
    <strong>English</strong> &nbsp;|&nbsp;
    <a href="README.zh-CN.md">简体中文</a> &nbsp;|&nbsp;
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

## Why SteamVR DynamicRes?

When pairing a high-resolution headset (such as single-eye 4K) with a mid-range GPU in heavily fluctuating VR titles like **VRChat**:

- Lightweight worlds run smoothly at crisp native resolution;
- Poorly optimized worlds, heavy post-processing, or mirrors immediately saturate the GPU and tank framerate;
- Traditional "fixed target FPS" scalers blindly blur the image during **CPU bottlenecks** (e.g., crowded instances where your CPU runs at 50 FPS while the GPU sits at 65% utilization).

**SteamVR DynamicRes** tracks **GPU 3D engine occupancy + real framerate gain**:

- **Preserve sharpness during CPU bottlenecks**: If the GPU is not saturated, resolution stays untouched.
- **Step down only when the GPU is the bottleneck**: Smoothly scales SteamVR render resolution on the fly without restarting VRChat.
- **Overshoot probe &amp; automatic rollback**: If stepping down yields neither higher FPS nor lower GPU frametime (CPU/VRAM ceiling), it **automatically rolls back to the sharper baseline** instead of staying blurry or locking up.
- **Turn spare GPU headroom back into clarity**: Gradually scales back up once heavy load passes or target FPS is met with spare headroom.

---

## Preview

### Main Window (Simple Mode)
<p align="center">
  <img src="docs/images/en/preview-simple.png" width="760" alt="Main Window (Simple Mode)" />
</p>

### Advanced Mode &amp; Settings
<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/images/en/preview-advanced.png" alt="Advanced Mode" />
      <br />
      <sub><strong>Advanced Mode</strong> (timing &amp; step fine-tuning)</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/images/en/preview-settings.png" alt="Settings Panel" />
      <br />
      <sub><strong>Settings Panel</strong> (language, GPU backend, SteamVR integration &amp; guards)</sub>
    </td>
  </tr>
</table>

---

## Key Features

- **Multi-Vendor GPU Telemetry (Zero External Dependencies)**:
  - **NVIDIA**: Native `nvml.dll` (3D core occupancy, VRAM, graphics clock &amp; board power; isolated from NVENC streaming encoder).
  - **AMD**: Native `amdadlx64.dll` (ADLX SDK for RX 5000/6000/7000/9000 dGPUs and Ryzen iGPUs; 3D occupancy, VRAM, clock &amp; power).
  - **Universal Fallback (Intel / Any WDDM GPU)**: Windows PDH 3D Engine performance counters matched by exact DXGI adapter LUID.
  - `Auto` mode selects the best backend automatically for your chosen GPU.
- **Live Per-Eye Pixel Readout**: Shows percentages offline, and automatically displays real per-eye pixel dimensions once connected to SteamVR (e.g., `30% · 1880*1880`), updating live as you scrub.
- **Drag-to-Scrub Controls**: Press and drag left/right on any parameter bar (hold `Shift` for fine adjustment), or click directly to type a number. Changes apply and save immediately.
- **SteamVR Lifecycle Integration**:
  - **Auto-launch with SteamVR** using dynamic manifest synchronization—moving the folder automatically cleans up stale manifest paths and re-registers the new executable path.
  - Supports **start minimized to tray**, **exit with SteamVR**, and **automatic original resolution restore on exit**.

---

## Getting Started

### 1. Requirements
- **OS**: Windows 10 / 11 (64-bit)
- **Runtime**: **[.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)** (framework-dependent package, ~660 KB)
- **Supported Apps**: OpenVR/SteamVR titles that apply live `supersampleScale` changes without restarting (e.g., **VRChat**, Resonite, ChilloutVR).

### 2. Installation &amp; Usage
1. Download the latest `SteamVRDynamicRes-vX.X.X-win-x64.zip` from [**Releases**](https://github.com/limelisest/SteamVRDynamicRes/releases).
2. Extract to any folder and run `SteamVRDynamicRes.exe`.
3. Launch **SteamVR** and **VRChat** as usual—the app connects automatically in background mode without forcefully starting SteamVR.

### 3. Quick Tips
- **Adjust values**: Drag left/right on any parameter row (`Shift` for fine steps), or single-click to type a number (`Enter` to confirm, `Esc` to cancel).
- **Quick actions**: Use `100%` to test full resolution or `Restore` to revert SteamVR's original supersampling settings immediately.
- **VRChat tip**: On high-pixel-density headsets (e.g., 4K per eye), lowering or disabling in-game **MSAA** frees substantial GPU fill-rate and VRAM.

---

## Parameters Reference

### 1. Core Parameters (Simple Mode)

<table>
  <thead>
    <tr>
      <th align="left" width="165">Parameter</th>
      <th align="center" width="88">Default</th>
      <th align="left">Description</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>Target FPS</strong></td>
      <td align="center"><code>60FPS</code></td>
      <td>Satisfaction target. Stops scaling down once FPS reaches this value; set to <code>0</code> to scale purely by GPU occupancy.</td>
    </tr>
    <tr>
      <td><strong>Scale-Down Trigger</strong></td>
      <td align="center"><code>90%</code></td>
      <td>GPU 3D occupancy threshold to start stepping down after being sustained for the hold duration.</td>
    </tr>
    <tr>
      <td><strong>Scale-Down Stop</strong></td>
      <td align="center"><code>80%</code></td>
      <td>Hysteresis stop line. Keeps stepping down until GPU drops ≤ this value; re-triggers only after rising above Trigger again.</td>
    </tr>
    <tr>
      <td><strong>Scale-Up Trigger</strong></td>
      <td align="center"><code>65%</code></td>
      <td>GPU occupancy threshold to begin gradually restoring resolution when below Max Resolution.</td>
    </tr>
    <tr>
      <td><strong>Min Resolution</strong></td>
      <td align="center"><code>50%</code></td>
      <td>Lower resolution floor to keep UI and text readable; shows per-eye pixels once connected to SteamVR.</td>
    </tr>
    <tr>
      <td><strong>Max Resolution</strong></td>
      <td align="center"><code>100%</code></td>
      <td>Upper resolution ceiling for scale-up recovery and post-loading resets.</td>
    </tr>
  </tbody>
</table>

### 2. Pacing &amp; Steps (Advanced Mode)

Switch the top segmented tab to **`Advanced`** to reveal:

<table>
  <thead>
    <tr>
      <th align="left" width="165">Parameter</th>
      <th align="center" width="88">Default</th>
      <th align="left">Description</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>Scale-Up Stop</strong></td>
      <td align="center"><code>78%</code></td>
      <td>Stops scaling up immediately if GPU occupancy exceeds this value to prevent oscillation.</td>
    </tr>
    <tr>
      <td><strong>Down Hold</strong></td>
      <td align="center"><code>3.0s</code></td>
      <td>Seconds GPU must stay above Scale-Down Trigger before starting downscaling (filters loading spikes).</td>
    </tr>
    <tr>
      <td><strong>Up Hold</strong></td>
      <td align="center"><code>8.0s</code></td>
      <td>Seconds GPU must stay below Scale-Up Trigger before restoring resolution.</td>
    </tr>
    <tr>
      <td><strong>Heavy Step Down</strong></td>
      <td align="center"><code>8%</code></td>
      <td>Resolution drop per step under severe GPU saturation (≥ 97%) for rapid recovery.</td>
    </tr>
    <tr>
      <td><strong>Light Step Down</strong></td>
      <td align="center"><code>4%</code></td>
      <td>Resolution drop per step under moderate overload (Trigger to 96%).</td>
    </tr>
    <tr>
      <td><strong>Step Up</strong></td>
      <td align="center"><code>5%</code></td>
      <td>Resolution increase per step while scaling back up.</td>
    </tr>
    <tr>
      <td><strong>Cooldown</strong></td>
      <td align="center"><code>2.0s</code></td>
      <td>Settle time after each resolution change so the engine finishes resizing render targets.</td>
    </tr>
    <tr>
      <td><strong>Up Interval</strong></td>
      <td align="center"><code>5.0s</code></td>
      <td>Minimum interval between consecutive scale-up steps.</td>
    </tr>
    <tr>
      <td><strong>Sample Window</strong></td>
      <td align="center"><code>2.5s</code></td>
      <td>Moving average window for GPU 3D occupancy smoothing.</td>
    </tr>
  </tbody>
</table>

### 3. Settings (Bottom-Right Gear Button)

#### General &amp; Hardware
<table>
  <thead>
    <tr>
      <th align="left" width="215">Option</th>
      <th align="left">Description</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>Language</strong></td>
      <td><code>Auto (System)</code>, <code>English</code>, <code>简体中文</code>, or <code>日本語</code>; updates the entire UI and tray immediately without restart.</td>
    </tr>
    <tr>
      <td><strong>Target GPU</strong></td>
      <td>Select which physical GPU to monitor (synced with the home dropdown, persisted by LUID).</td>
    </tr>
    <tr>
      <td><strong>Detection Mode</strong></td>
      <td><code>Auto</code> (NVML / ADLX / Generic by vendor), <code>NVIDIA (NVML)</code>, <code>AMD (ADLX)</code>, or <code>Universal (Windows PDH)</code>.</td>
    </tr>
    <tr>
      <td><strong>App Filter</strong></td>
      <td>Leave empty for all VR apps; enter a keyword or Steam AppID (e.g., <code>438100</code> for VRChat only).</td>
    </tr>
  </tbody>
</table>

#### SteamVR Integration
<table>
  <thead>
    <tr>
      <th align="left" width="215">Option</th>
      <th align="left">Description</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>Auto-Launch with SteamVR</strong></td>
      <td>Registers an OpenVR manifest for automatic startup; automatically repairs the path if the app folder is moved.</td>
    </tr>
    <tr>
      <td><strong>Start Minimized to Tray</strong></td>
      <td>Starts silently in the system tray when launched by SteamVR.</td>
    </tr>
    <tr>
      <td><strong>Exit with SteamVR</strong></td>
      <td>Automatically closes the app (and restores original resolution) when SteamVR shuts down.</td>
    </tr>
  </tbody>
</table>

#### Scaling &amp; Protection
<table>
  <thead>
    <tr>
      <th align="left" width="215">Option</th>
      <th align="left">Description</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>Low-Clock Guard (NVML)</strong></td>
      <td>Prevents false downscaling caused by GPU power-saving downclocking inflating percentage occupancy.</td>
    </tr>
    <tr>
      <td><strong>Rollback on No FPS Gain</strong></td>
      <td>If 2 probe steps yield neither higher FPS nor lower GPU frametime, rolls back to the sharper baseline and retries after 15s (or immediately on FPS drop / map load).</td>
    </tr>
    <tr>
      <td><strong>Reset Max Res on Map Load</strong></td>
      <td>Restores Max Resolution immediately after a scene loading transition finishes.</td>
    </tr>
    <tr>
      <td><strong>Active Only in VR Apps</strong></td>
      <td>Pauses dynamic scaling when no VR scene application is running.</td>
    </tr>
    <tr>
      <td><strong>Restore Resolution on Exit</strong></td>
      <td>Restores the backed-up original SteamVR <code>supersampleScale</code> and manual override flag on exit.</td>
    </tr>
  </tbody>
</table>

---

## Building from Source

Requires **.NET 10 SDK** (Windows x64). Zero third-party NuGet dependencies.

```powershell
# Run 14 unit + hardware tests & isolated GUI smoke test (-> runtime-test/)
.\build-test.ps1

# Deploy/update local resident package (-> runtime/, preserves user config & manifest)
.\deploy-local.ps1

# Build clean framework-dependent distribution archive (-> dist/)
.\build-dist.ps1
```
