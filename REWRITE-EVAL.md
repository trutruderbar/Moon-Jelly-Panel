# Jelly Panel 重寫評估：Rust / C 的可行性

> 建立日期：2026-11-12 · 目的：評估改用 Rust 或 C 重寫能否「減少損耗」（記憶體／CPU／磁碟／啟動時間）
> 結論先講：**換掉 C# 主程式幾乎沒賺頭（只省 ~7%）；真正的損耗 92% 在 WebView2（Chromium）。
> 要大幅省損耗 = 整個 UI 走原生，代價是 2-3 個月工程 + 失去內建瀏覽器功能。**

---

## 1. 實測數據（2026-11-12，剛開完機、首頁、v1.2.0）

| 程序 | 工作集 (WS) | 私有記憶體 |
|---|---|---|
| **JellyPanel.exe（C# .NET FX 主程式）** | **35.2 MB** | **24.7 MB** |
| WebView2：瀏覽器主程序 | 124.5 MB | 372.4 MB* |
| WebView2：渲染程序（面板 UI） | 83.5 MB | 38.5 MB |
| WebView2：GPU 程序 | 99.1 MB | 28.2 MB |
| WebView2：工具程序 ×3 | 73 MB | 20 MB |
| **合計（7 個程序）** | **≈ 415 MB** | **≈ 484 MB** |

\* 瀏覽器主程序的私有記憶體含大量保留/共用區塊，比較時以工作集合計 415 MB 為準。

**損耗解剖：C# 主程式只佔 8%，Chromium 佔 92%。**

其他損耗（已優化過的）：
- 磁碟：WebView2 快取已設 50 MB 上限 + 啟動清理（此前為 139 MB 且無上限）
- CPU：閒置 20 秒後動畫降 30 FPS、隱藏時暫停資料流（pauseFeeds）、yt 隱藏 1 分鐘後凍結
- 啟動：.NET JIT + WebView2 初始化 ≈ 2-3 秒（其中 Chromium 佔大宗）

---

## 2. 四個選項

### 選項 A：維持 C# + WebView2（現狀）＋小優化
- 已做：快取上限、閒置降 FPS、隱藏暫停、yt 凍結
- 可再加（小工程）：離開「瀏覽器」分頁逾 10 分鐘後**整個銷毀** yt WebView2（省下一個渲染程序 ≈ 40 MB），下次進入重開（代價：首次進入慢 0.5-1 秒）
- 收益：≈ 40-60 MB（10-15%）；工程：半天
- **這是 CP 值最高的一步**

### 選項 B：Rust/C 重寫「主程式」，UI 仍用 WebView2（Tauri 式）
- 做什麼：把 5,100 行 C# 換成 Rust（windows-rs / wmi crate / nvml-wrapper），UI 的 6,800 行 JS 原封不動
- 收益：主程序 35 MB → 約 5-10 MB，**總共只省 ≈ 30 MB（7%）**；exe 從 215 KB 變 3-6 MB（單檔）
- 順帶：無 GC、磁碟寫入更少（只有設定/筆記/塗鴉）
- **結論：不划算。** 損耗大頭根本不在主程式，等於花 2-4 週換 7%
- 唯一加分：單檔部署較漂亮、無 .NET FX 相依（Win10 1809 內建，其實本來就無痛）

### 選項 C：Rust 全原生 UI（egui / iced / Slint + windows-rs）★唯一真正省損耗的路
- 做什麼：UI 全部重刻（dock、卡片、圖表、軟體果凍物理、寵物、6 款遊戲、塗鴉板…）
- 收益預估：**總記憶體 ≈ 40-80 MB（省 340-440 MB，-85%）**；啟動 < 0.5 秒；閒置磁碟寫入 ≈ 0
- 工程量：**2-3 個月**（全職估算；含學習曲線則更久）
  - 後端移植對映：CoreAudio→windows-rs、SMTC 媒體→windows-rs(WinRT)、WMI→wmi crate、NVML→nvml-wrapper、Brightness→PhysMon+Windows.WMI、捷徑/Junction→手寫 COM
  - UI 對映：6,800 行 JS/CSS 重寫成 egui/iced；果凍軟體物理可用同一套數學移植；2D 遊戲用同一套 canvas 概念重畫
- **重大代價（決定性）：失去「內建瀏覽器」分頁**。那本來就是 WebView2 才有的功能；原生 UI 要嘛拿掉、要嘛內嵌 CEF（等於把 Chromium 請回來，記憶體省不到）、要嘛開外部瀏覽器
- 觸控/手寫在原生 UI 要自己處理（Rust 的 winit 有 pointer events，壓力感應可用）

### 選項 D：C 全原生（Win32 + Direct2D）
- 收益同選項 C（甚至再少 5-10 MB）
- 代價：字串/COM/GDI 資源全手動管理，開發速度約 Rust 的一半，出錯面（記憶體/句柄洩漏）大得多
- **結論：不建議。** Rust 用 C 級的效能給 C# 級的安全，這專案沒有非 C 不可的理由（無驅動、無極小 MCU、無現成 C 函式庫相依）

---

## 3. 對照總表

| | A 現狀+微調 | B Rust host | C Rust 全原生 | D C 全原生 |
|---|---|---|---|---|
| 記憶體總量 | ≈ 375 MB | ≈ 385 MB | **≈ 40-80 MB** | ≈ 35-75 MB |
| 相比現狀 | -10% | **-7%** | **-85%** | -85% |
| 啟動時間 | 2-3 秒 | 2-2.5 秒 | **< 0.5 秒** | < 0.5 秒 |
| 閒置磁碟寫入 | 快取少量 | 快取少量 | **≈ 0** | ≈ 0 |
| 內建瀏覽器分頁 | ✓ | ✓ | **✗（結構性失去）** | ✗ |
| 工程量 | 0.5 天 | 2-4 週 | **2-3 個月** | 4-6 個月 |
| 風險 | 無 | COM 移植臭蟲 | 全部重測 + 功能取捨 | 記憶體安全 |
| 部署 | 資料夾 + WebView2（系統內建） | 單檔 + WebView2 | 單檔免安裝 | 單檔免安裝 |

---

## 4. 建議

1. **現階段不重寫。** C# 主程式實測只有 35 MB、CPU 閒置近零、磁碟已封頂 — 瓶頸 92% 在 Chromium，而 Chromium 正是「果凍 UI + 內建瀏覽器 + 觸控網頁」的載體。
2. **先做選項 A 的小優化**（yt WebView2 閒置銷毀），半天工程省 10-15%，風險零。
3. **什麼情況下才值得走選項 C（Rust 全原生）：**
   - 目標裝置記憶體 ≤ 4 GB 且同時開遊戲（面板 400 MB 變成有感）
   - 或想要「開機即顯示 < 0.5 秒」的 kiosk 體感
   - 或不再需要內建瀏覽器分頁
   三個條件成立兩個以上，再啟動重寫；屆時建議分三階段：骨架+監控頁 → 音訊/媒體/相簿 → 遊戲與寵物。
4. **C（選項 D）直接排除。**

---

## 5. 若未來走 Rust：技術對映速查

| 現有（C#） | Rust 對應 |
|---|---|
| WinForms 視窗/全螢幕/不搶焦點 | winit / tao（WS_EX_NOACTIVATE 可設） |
| WebView2（若保留） | webview2-com / wry |
| 全原生 UI | egui（最快上手）/ iced（Elm 架構）/ Slint（宣告式，觸控友善） |
| CoreAudio 音量/裝置/loopback | windows-rs（COM 介面照搬現有定義） |
| SMTC 媒體控制 | windows-rs（WinRT GlobalSystemMediaTransportControls） |
| WMI（記憶體/磁碟/亮度） | wmi crate（COM） |
| NVIDIA NVML | nvml-wrapper crate |
| DXGI GPU 計數器 | windows-rs + PerfCounters 無現成 crate → 需 PDH API |
| 行程/前景視窗 | windows-rs（Toolhelp32 / EnumWindows） |
| JSON 設定 | serde_json |

> 決策紀錄：2026-11-12 評估完成，選擇「選項 A + 暫不重寫」。
