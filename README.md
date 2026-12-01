# Moon Jelly Panel

> 海月水母——日文的「海月（くらげ）」指的就是水母。一塊在副螢幕上安靜發光的桌面面板，裡面還住著一隻軟體果凍寵物。

![首頁](docs/screenshots/home.jpg)

放在副螢幕上的 Windows 控制面板：系統監控、媒體控制、小工具、小遊戲、相簿、塗鴉與內建瀏覽器，並可用手機從區網遙控。

C#（WinForms + WebView2）主程式搭配原生 JavaScript 前端。主程式建置不需要 SDK 或套件管理器；所有資料存在本機，唯一對外的網路介面是區網內的行動遙控頁（天氣功能會向 ipapi.co 與 open-meteo 取得資料）。

> 命名說明：執行檔與程式內部保留開發代號 **JellyPanel**（`JellyPanel.exe`、`app.jellypanel` 虛擬主機），公開專案名為 **moonjelly-panel**。

## 功能

### 監控
![監控](docs/screenshots/monitor.jpg)

- CPU / GPU / 記憶體 / 磁碟 / 網路即時圖表，各程式的磁碟讀寫歸因。
- PresentMon 獨立 FPS 讀數，並顯示前景視窗所在螢幕的更新率。
- 每日使用量統計；診斷頁面可檢視服務狀態與錯誤紀錄。

### 媒體
- 系統與各程式的音量混音器、音訊視覺化、YouTube 專頁。
- 可搭配 Ambient light 擴充功能做出螢幕環境光。
- 音效板：把 mp3/wav 丟進指定資料夾就能一鍵播放。

### 控制與小工具
![快捷徑](docs/screenshots/deck.jpg)

- 快捷徑卡片：Spotify、YouTube、Discord、Steam 等應用一鍵開啟；會讀取 Steam 的 `libraryfolders.vdf` 列出已安裝遊戲並直接啟動。
- 剪貼簿歷史（可釘選）、便條、塗鴉板（截圖匯入畫箭頭寫字）、小算盤。
![控制與小工具](docs/screenshots/control.jpg)
- OCR 截圖取字、螢幕亮度調節、觸控鍵盤、睡眠計時、前景視窗搬到指定螢幕。
- 遊戲模式：一鍵切換勿打擾、高效能電源計畫，離開時還原。
- 行程管理：聚焦或關閉佔資源的程式；開機自動啟動開關。

### 行動遙控
- 手機掃 QR 配對後可送方向鍵、OK、音量、截圖與鎖定。HTTP 只綁定選定的區網介面，配對使用 256-bit 隨機 token，12 小時到期、可撤銷，並檢查請求來源。

### 內容
- 瀏覽器：分頁式 WebView2 網頁瀏覽，分頁可用滑鼠、觸控或鍵盤排序，保留離線狀態與網址還原。
- 相簿：資料夾連結投影片；遊戲截圖資料夾可接入，讓 Xbox Game Bar 截圖自動出現在投影片。
- 遊樂場：踩地雷、方塊放置、洪水填色、疊塔等小遊戲，支援觸控與鍵盤。
![遊樂場](docs/screenshots/arcade.png)
- 待機畫面：時鐘、天氣（ipapi.co 定位 + open-meteo，30 分鐘快取）與沉睡的果凍寵物。
- 果凍寵物：住在面板裡的軟體物理（softbody）生物，可取名、會餵食、會鬧情緒，摸牠會晃。
- 塗鴉板：截圖匯入畫箭頭、寫字，存檔或複製回剪貼簿。
![塗鴉板](docs/screenshots/draw.jpg)
- 備份：可攜式備份檔的預覽、選擇性還原與失敗回滾。

## 系統需求

- Windows 10/11 x64，含 WebView2 Runtime（多半已內建）。
- 建置：Windows 內建 .NET Framework x64 編譯器，不需另裝 SDK。
- 測試：Node.js。

## 建置

```powershell
.\build.ps1            # 編譯到 .\app\JellyPanel.exe（加 -Run 直接啟動）
.\package.ps1          # 打包成可攜式資料夾（-IncludeAmbient 一併附上環境光擴充功能）
```

`build.ps1` 會自動從 nuget.org 下載 WebView2 SDK、從官方 GitHub release 下載 PresentMon 2.6.0，兩者都以寫死的 SHA-256 驗證，過程不需要系統管理員權限。

## 測試

```powershell
.\tests\run.ps1        # JavaScript 與原生回歸檢查（僅綁 loopback，不動真實系統設定）
.\tests\smoke.ps1      # 開啟真實 WebView2 視窗的煙霧測試
```

涵蓋範圍與限制見 [tests/README.md](tests/README.md)。

## 專案結構

| 目錄 | 內容 |
|---|---|
| `src/` | C# 主程式：WebView2 host、音訊擷取與混音、系統監控、遙控伺服器、備份 |
| `ui/` | 原生 JS/CSS 前端，經 `app.jellypanel` 虛擬主機載入 |
| `tests/` | 回歸檢查、煙霧測試與其說明 |
| `reports/` | 實機量測報告（CHANGELOG 中的驗證連結指向這裡） |
| `assets/` | 圖示與第三方授權文件 |

## 文件

- [PLAN.md](PLAN.md)：功能計畫與實作進度。
- [CHANGELOG.md](CHANGELOG.md)：各版本變更與驗證紀錄。
- [REWRITE-EVAL.md](REWRITE-EVAL.md)：改用 Rust/C 重寫的成本評估。

## 授權

MIT，見 [LICENSE](LICENSE)。

第三方元件：

- [PresentMon](https://github.com/GameTechDev/PresentMon)（MIT）— [授權](assets/PresentMon-LICENSE.txt)
- [Nayuki QR Code generator](https://www.nayuki.io/page/qr-code-generator-library)（MIT）— [說明與來源雜湊](ui/js/vendor/README.md)
- Ambient light for YouTube 擴充功能 — [授權](assets/Ambient-light-LICENSE.txt)
