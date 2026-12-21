<div align="center">
  <img src="src/SteamVRDynamicRes.App/Assets/logo.png" width="84" height="84" alt="SteamVR DynamicRes Logo" />
  <h1>SteamVR DynamicRes</h1>
  <p><strong>GPU 3D 使用率とフレームレート向上に基づいて SteamVR レンダリング解像度を自動制御する軽量ツール</strong></p>
  <p>
    <a href="README.md">English</a> &nbsp;|&nbsp;
    <a href="README.zh-CN.md">简体中文</a> &nbsp;|&nbsp;
    <strong>日本語</strong>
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

## 概要

片目 4K クラスの高解像度 HMD とミドルレンジ GPU の組み合わせで **VRChat** など負荷変動の激しい VR アプリを遊ぶ際、以下の問題が起こりがちです。

- 軽いワールドでは高解像度のまま鮮明に動作する；
- 最適化の甘いワールドや重いシェーダー・ミラーの近くでは GPU が 100% に張り付き、FPS が急落する；
- 従来の「固定目標 FPS」基準のツールは、大人数インスタンスでの **CPU ボトルネック**（例：CPU 律速で 50 FPS だが GPU 使用率は 65%）でも解像度を無理やり下げてしまい、FPS が上がらないまま画質だけが低下する。

**SteamVR DynamicRes** は **GPU 3D 使用率 + 実際のフレームレート改善** に基づいて制御します：

- **CPU 律速時は高画質を維持**：GPU に余裕がある間は解像度を落としません。
- **GPU が限界の時だけ段階的に引き下げ**：VRChat などの対応アプリでは再起動なしでリアルタイムに解像度が反映されます。
- **オーバーシュート試行 ＋ 効果なし時の自動ロールバック**：CPU や VRAM が天井に達していて解像度を下げても FPS・GPU フレーム時間が改善しない場合、**試行前の高解像度に自動で戻して画質を守ります**（途中で永久ロックしません）。
- **負荷が下がったら自動で高解像度に復帰**：軽い場所へ移動したり目標 FPS に余裕が出たりすると、緩やかに元の解像度へ引き上げます。

---

## 画面プレビュー

### メイン画面（シンプルモード）
<p align="center">
  <img src="docs/images/ja/preview-simple.png" width="760" alt="メイン画面（シンプルモード）" />
</p>

### 詳細モードと設定パネル
<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/images/ja/preview-advanced.png" alt="詳細モード" />
      <br />
      <sub><strong>詳細モード</strong>（待機時間・ステップ幅の細かな調整）</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/images/ja/preview-settings.png" alt="設定パネル" />
      <br />
      <sub><strong>設定パネル</strong>（言語切替・GPU 検出方式・SteamVR 連動・保護機能）</sub>
    </td>
  </tr>
</table>

---

## 主な機能

- **全 GPU メーカー対応（外部依存なし）**：
  - **NVIDIA**：ドライバ標準の `nvml.dll` を直接呼び出し（3D 使用率・VRAM・クロック・消費電力、配信用 NVENC 負荷の影響を受けません）。
  - **AMD**：ドライバ標準の `amdadlx64.dll`（ADLX）に対応（RX 5000/6000/7000/9000 および Ryzen 内蔵 GPU の使用率・VRAM・クロック・電力を取得）。
  - **汎用モード（Intel / その他 WDDM GPU）**：Windows 標準 PDH 3D エンジンカウンター ＋ DXGI LUID 照合で特定ドライバ不要。
  - `自動` モードでは選択した GPU に応じて最適なバックエンドを自動選択します。
- **片目ピクセル解像度のリアルタイム表示**：SteamVR 未接続時はパーセントのみ表示し、接続後は実際の片目レンダリング解像度（例：`30% · 1880*1880`）を連動表示します。
- **ドラッグ＆クリック数値バー**：各パラメータバーを**左右ドラッグ**で滑らかに調整（`Shift` キー併用で微調整）、**クリック**で数値の直接入力が可能。変更は即時反映・自動保存されます。
- **SteamVR 連動機能**：
  - **SteamVR 連動自動起動**：フォルダを移動しても次回接続時に古いマニフェストを整理し、新しいパスを自動修復します。
  - **連動起動時のトレイ最小化**、**SteamVR 終了時の自動終了**、**終了時の元解像度自動復元**に対応。

---

## クイックスタート

### 1. 動作要件
- **OS**：Windows 10 / 11 (64-bit)
- **ランタイム**：**[&#46;NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)**（配布パッケージには含まれません／約 660 KB）
- **対応アプリ**：実行中に SteamVR の `supersampleScale` 変更を即時反映できるタイトル（**VRChat**、Resonite、ChilloutVR など）

### 2. インストールと使い方
1. [**Releases**](https://github.com/limelisest/SteamVRDynamicRes/releases) から最新の `SteamVRDynamicRes-vX.X.X-win-x64.zip` をダウンロードします。
2. 任意のフォルダに展開し、`SteamVRDynamicRes.exe` を起動します。
3. 通常通り **SteamVR** と **VRChat** を起動すれば自動でバックグラウンド接続されます（SteamVR 未起動時は待機するだけで勝手に起動しません）。

### 3. 操作のコツ
- **数値変更**：バー上で**左クリックしたまま左右ドラッグ**（`Shift` で微調整）、または**シングルクリック**で数値をキーボード入力（`Enter` 確定 / `Esc` キャンセル）。
- **クイック操作**：`100%` ボタンで一時確認、`復元` ボタンで SteamVR 元の解像度設定にすぐ戻せます。
- **VRChat おすすめ設定**：高解像度 HMD ではゲーム内 **MSAA をオフまたは 2x** に抑えると、GPU 負荷と VRAM 消費を大きく節約できます。

---

## パラメータ説明

### 1. 基本パラメータ（シンプルモード）

<table>
  <thead>
    <tr>
      <th align="left" width="150">パラメータ</th>
      <th align="center" width="88">初期値</th>
      <th align="left">説明</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>目標フレームレート</strong></td>
      <td align="center"><code>60FPS</code></td>
      <td>満足ライン。実 FPS がこの値以上なら解像度を下げません。<code>0</code> で FPS 条件を無視します。</td>
    </tr>
    <tr>
      <td><strong>低下開始しきい値</strong></td>
      <td align="center"><code>90%</code></td>
      <td>解像度低下を開始する GPU 3D 使用率の上限。待機時間以上超え続けると段階的に下げます。</td>
    </tr>
    <tr>
      <td><strong>低下停止しきい値</strong></td>
      <td align="center"><code>80%</code></td>
      <td>低下を止めるライン。GPU 使用率がこの値以下になるまで下げ、停止後は再び「低下開始」を超えるまで下げません。</td>
    </tr>
    <tr>
      <td><strong>復帰開始しきい値</strong></td>
      <td align="center"><code>65%</code></td>
      <td>画質を元に戻し始める GPU 使用率。上限未満かつこの値以下（または目標 FPS 達成＋余裕あり）で徐々に上げます。</td>
    </tr>
    <tr>
      <td><strong>最小解像度</strong></td>
      <td align="center"><code>50%</code></td>
      <td>メニュー文字が読めなくなるのを防ぐ下限。SteamVR 接続時は片目ピクセル数も併記されます。</td>
    </tr>
    <tr>
      <td><strong>最大解像度</strong></td>
      <td align="center"><code>100%</code></td>
      <td>解像度の上限。負荷低下時の復帰先およびワールド移動時のリセット先になります。</td>
    </tr>
  </tbody>
</table>

### 2. タイミングとステップ（詳細モード）

右上のタブを **`詳細（高級）`** に切り替えると表示されます：

<table>
  <thead>
    <tr>
      <th align="left" width="150">パラメータ</th>
      <th align="center" width="88">初期値</th>
      <th align="left">説明</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>復帰停止しきい値</strong></td>
      <td align="center"><code>78%</code></td>
      <td>解像度を上げている途中で GPU 使用率がこれを超えたら即停止し、上下のバタつきを防ぎます。</td>
    </tr>
    <tr>
      <td><strong>低下待機時間</strong></td>
      <td align="center"><code>3.0s</code></td>
      <td>「低下開始」を超え続けてから低下を実行するまでの秒数（読み込みスパイクを除外）。</td>
    </tr>
    <tr>
      <td><strong>復帰待機時間</strong></td>
      <td align="center"><code>8.0s</code></td>
      <td>「復帰開始」を下回り続けてから解像度を上げ始めるまでの秒数。</td>
    </tr>
    <tr>
      <td><strong>高負荷ステップ</strong></td>
      <td align="center"><code>8%</code></td>
      <td>GPU が極度の高負荷（≥ 97%）のときに 1 回で下げる幅。重いワールドで素早く回復させます。</td>
    </tr>
    <tr>
      <td><strong>軽負荷ステップ</strong></td>
      <td align="center"><code>4%</code></td>
      <td>中程度の過負荷（低下開始 〜 96%）のときに 1 回で下げる幅。</td>
    </tr>
    <tr>
      <td><strong>復帰ステップ</strong></td>
      <td align="center"><code>5%</code></td>
      <td>負荷に余裕ができた際に 1 回で上げる幅。</td>
    </tr>
    <tr>
      <td><strong>切替クールダウン</strong></td>
      <td align="center"><code>2.0s</code></td>
      <td>解像度変更後の安定待機時間。ゲーム側のレンダーターゲット更新完了を待ちます。</td>
    </tr>
    <tr>
      <td><strong>復帰間隔</strong></td>
      <td align="center"><code>5.0s</code></td>
      <td>連続して解像度を戻す際のステップ間隔。</td>
    </tr>
    <tr>
      <td><strong>平滑化ウィンドウ</strong></td>
      <td align="center"><code>2.5s</code></td>
      <td>GPU 3D 使用率の移動平均ウィンドウ（単発フレームのノイズを平滑化）。</td>
    </tr>
  </tbody>
</table>

### 3. 設定項目（右下の「設定」ボタン）

#### 一般とハードウェア
<table>
  <thead>
    <tr>
      <th align="left" width="215">項目</th>
      <th align="left">説明</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>言語</strong></td>
      <td><code>自動 (システム言語)</code> / <code>English</code> / <code>简体中文</code> / <code>日本語</code> を再起動なしで即時切替できます。</td>
    </tr>
    <tr>
      <td><strong>対象 GPU</strong></td>
      <td>監視する物理 GPU を選択します（メイン画面のドロップダウンと連動、LUID で保存）。</td>
    </tr>
    <tr>
      <td><strong>検出方式</strong></td>
      <td><code>自動</code>（GPU に応じて NVML / ADLX / 汎用を選択）、<code>NVIDIA (NVML)</code>、<code>AMD (ADLX)</code>、<code>汎用 (Windows PDH)</code>。</td>
    </tr>
    <tr>
      <td><strong>アプリフィルタ</strong></td>
      <td>空欄で全 VR アプリ対象。キーワードまたは AppID（例：VRChat のみなら <code>438100</code>）を指定可能。</td>
    </tr>
  </tbody>
</table>

#### SteamVR 連動
<table>
  <thead>
    <tr>
      <th align="left" width="215">項目</th>
      <th align="left">説明</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>SteamVR 連動自動起動</strong></td>
      <td>公式 OpenVR マニフェストで自動起動を登録。フォルダ移動時も旧パスを自動整理・修復します。</td>
    </tr>
    <tr>
      <td><strong>連動起動時にトレイへ最小化</strong></td>
      <td>SteamVR から起動された際、メイン画面を出さずにタスクトレイへ常駐します。</td>
    </tr>
    <tr>
      <td><strong>SteamVR 終了時に自動終了</strong></td>
      <td>SteamVR の終了を検知して本アプリも終了します（元解像度の復元も実行）。</td>
    </tr>
  </tbody>
</table>

#### 制御と保護
<table>
  <thead>
    <tr>
      <th align="left" width="215">項目</th>
      <th align="left">説明</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>低クロック誤判定防止 (NVML)</strong></td>
      <td>省電力ダウンクロック時の見かけ上の高使用率による誤低下を防ぎます。</td>
    </tr>
    <tr>
      <td><strong>FPS 改善なし時の自動ロールバック</strong></td>
      <td>2 段階下げても FPS や GPU フレーム時間が改善しない場合、試行前の高解像度に自動で戻し、15 秒後（または FPS 再低下・ワールド移動時）に再試行します。</td>
    </tr>
    <tr>
      <td><strong>ロード完了後に最大解像度へ戻す</strong></td>
      <td>ワールド移動などのローディング画面終了時に最大解像度へ即時リセットします。</td>
    </tr>
    <tr>
      <td><strong>VR アプリ実行中のみ有効</strong></td>
      <td>VR ゲームが起動している間だけ動作し、SteamVR 待機画面では解像度を変更しません。</td>
    </tr>
    <tr>
      <td><strong>終了時に元の SteamVR 解像度を復元</strong></td>
      <td>終了時に変更前の <code>supersampleScale</code> と手動オーバーライド設定を自動復元します。</td>
    </tr>
  </tbody>
</table>

---

## ソースからのビルド（開発者向け）

必要環境：**.NET 10 SDK**（Windows x64）、外部 NuGet パッケージ不要。

```powershell
# 14 項目のテスト＋独立テスト環境でのスモーク検証（runtime-test/ に出力）
.\build-test.ps1

# ローカル常駐版へ更新（runtime/ に出力、個人設定とマニフェストを維持）
.\deploy-local.ps1

# 配布用 ZIP パッケージ作成（dist/ に出力、ランタイム・個人設定を含まない）
.\build-dist.ps1
```
