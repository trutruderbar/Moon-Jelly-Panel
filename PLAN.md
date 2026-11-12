# Jelly Panel 功能計畫表

> 建立日期：2026-11-12（v1.2.0.0 完成後的提案）
> 參考來源：Touch Portal、Macro Deck 3、Flow Launcher、Xbox Game Bar 的功能設計
> 用法：想做的把 `- [ ]` 改成 `- [x]`；也可直接在項目後面加註（例如「A1 要加溫度監控」）。
> 實作線索寫的是現有程式碼裡可以用的模組，之後叫我實作時直接說編號即可。

---

## 狀態圖例

| 符號 | 意思 |
|---|---|
| `- [ ]` | 候選，還沒決定 |
| `- [x]` | 已決定要做 |
| ✅ | 已完成（完成後改成 `- [x] ✅` 並在最後紀錄） |
| 🚧 | 進行中 |
| ❌ | 不做（保留編號避免重複討論） |

---

## 🎮 遊玩體驗類

- [x] **A2 遊戲截圖／錄影鈕** `難度:低`
  - 發送 `Win+Alt+PrtScn` 截圖、`Win+Alt+R` 錄影（Xbox Game Bar），做成 deck 大按鈕。
  - 加碼：把「擷取」資料夾自動連結進相簿（album 本來就支援資料夾連結）→ 截圖自動出現在投影片。
  - 實作線索：`SystemControl.SendCombo()` 已能發組合鍵；`Album.AddPaths()` 已能連結資料夾。

- [x] **B2 截圖 → 塗鴉板** `難度:中`
  - 一鍵截圖（全螢幕或框選）直接丟進塗鴉板畫箭頭寫字，存檔或複製回剪貼簿。
  - 實作線索：`Graphics.CopyFromScreen` 截圖；塗鴉板已有 `draw.autosave/draw.save` 管線，加一個 `draw.import` 指令即可；框選要做一個全螢幕半透明 overlay。

- [x] **A1 遊戲模式（一鍵專注）** `難度:中`
  - 一顆大開關：Windows 勿打擾（關通知）、電源計畫切高效能、暫停待機畫面/特效、可選釋放記憶體；離開一鍵還原。
  - 實作線索：`SystemControl.SetPlan()`、電源覆疊 `sys.overlay`；勿打擾用 WinRT `Windows.UI.Notifications` quiet hours 或Focus Assist API；`SysMonitor` 已有記憶體資訊。

- [x] **A5 麥克風／Discord 一鍵靜音** `難度:低`
  - (a) 直接靜音 Discord 的音訊工作階段（含麥克風）；(b) 或發送 Discord 靜音熱鍵 `Ctrl+Shift+M`。
  - 實作線索：`AudioService` 已支援 per-session 靜音（`SetSession`），控制頁已有 session 列表，缺的是把「特定 App 的 session」做成 deck 開關。

- [x] **A3 音效板（Soundboard）** `難度:中`
  - 音效資料夾丟 mp3/wav → 大按鈕 grid，點了播放；可選輸出到喇叭或虛擬麥克風（給 Discord）。
  - 實作線索：播放可用 `SoundPlayer`/Media Foundation；輸出裝置選擇用現有 `CoreAudio`；UI 沿用 deck 的 tile。

- [x] **A4 Steam 遊戲牆** `難度:中`
  - 讀 `libraryfolders.vdf` 列出已安裝遊戲，封面用 Steam 本地 grid 圖（離線可用），點一下 `steam://rungameid/<id>` 啟動。
  - 實作線索：新 `Steam.cs` 解析 vdf；封面在 `%ProgramFiles(x86)%\Steam\userdata\<id>\config\grid\`；啟動用 `sys.launch` 同樣的 Shell 執行方式。

- [x] **A6 睡眠計時器** `難度:低`
  - 「30 分／1 小時／自訂」後睡眠或關機，顯示倒數、可取消。看片睡著不會開整夜。
  - 實作線索：`SystemControl.Power()` 已有 sleep/shutdown；C# `Timer` 倒數 + 面板 toast 提醒。

- [x] **A7 遊戲時間統計** `難度:中`
  - 追蹤每天前景遊戲時數（行程白名單），面板顯示「今天玩了 3.2 小時」。
  - 實作線索：`ProcMonitor` 已在前景取樣（`fgTimer` 也在 MainForm 記錄 lastExternal）；統計存 `Store`，監控頁加一張卡。

---

## 💼 工作效率類

- [x] **B1 剪貼簿歷史** `難度:中`
  - 監聽系統剪貼簿，面板列出最近 20 筆（文字／圖片縮圖），點一下貼回剛剛的工作視窗。
  - 實作線索：`Native.AddClipboardFormatListener` + `WM_CLIPBOARDUPDATE`；貼回用現有 `FocusExternalForKeys()` + 發送 `Ctrl+V`；圖片預覽走 `img.jellypanel` 同款管道。

- [x] **B3 OCR 擷取文字** `難度:中`
  - 截圖 → Windows 內建 OCR → 圖裡文字進剪貼簿（攻略、影片字幕都抓得到）。
  - 實作線索：`Windows.Media.Ocr`（build.ps1 已參照 Windows.Media.winmd，直接可用）；可與 B2 共用截圖管線。

- [x] **B4 觸控計算機** `難度:低`
  - 大按鈕計算機卡片／小頁，結果一鍵進剪貼簿。
  - 實作線索：純前端 + `navigator.clipboard` 或 bridge 新指令；最適合先做的暖身項目。

- [x] **B5 待辦清單（便條加核取方塊）** `難度:低`
  - 在多頁筆記加「核取清單」類型，打勾、劃掉、自動沉底。
  - 實作線索：`notes.json` 項目加 `type` 與 `done` 欄位；home.js notesCard 加渲染分支。

- [x] **B6 瀏覽器書籤列** `難度:低`
  - 瀏覽器頁可自訂書籤 chips（存在設定），點一下直達；長按編輯。
  - 實作線索：`store.set('browser.bookmarks', [...])`；youtube.js 的 yt-quick 已是現成樣式。

- [x] **B7 視窗搬家／虛擬桌面** `難度:低`
  - 「把前景視窗丟去主螢幕／觸控螢幕」按鈕 + `Win+Ctrl+方向鍵` 切虛擬桌面。
  - 實作線索：搬視窗用 `SetWindowPos`（Native.cs 已有 P/Invoke 基礎）；桌面切換用 `SystemControl.SendCombo()`。

---

## 🖥 系統與面板加分項

- [x] **C1 磁碟空間監控** `難度:低`
  - 監控頁加磁碟使用率卡（含每顆槽的用量條）。裝大遊戲前先看空間。
  - 實作線索：`SysMonitor.BuildStatic()` 加 `DriveInfo`；圖示庫已有 `disk`。

- [x] **C2 系統警報** `難度:中`
  - CPU/GPU 溫度、RAM、磁碟超過自訂門檻 → 面板果凍風 toast + 監控頁數值變紅。
  - 實作線索：`SysMonitor` stats 已含溫度；前端 `toast()` + `loadColor()` 已支援警示色；門檻存 `Store`。

- [x] **C3 天氣小卡** `難度:低`
  - 首頁小卡：天氣＋溫度（open-meteo 免費 API、免金鑰；記得處理離線 fallback）。
  - 實作線索：bridge 新 `net.get` 之類的 HTTP 指令（C# `HttpClient`）；首頁 grid 跟 note 同排再切一格。

- [x] **C4 deck 進化：狀態型按鈕與滑桿** `難度:中`
  - 快捷鍵按鈕支援「開關型」（顯示目前狀態、變色）與「滑桿型」（如螢幕亮度直接拉）。
  - 實作線索：`core/actions.js` 動作系統擴充 `state` 回報；`bridge` 已有事件通道可推狀態。

- [x] **C5 手機遙控（Web client）** `難度:高`
  - 面板內建小 HTTP server，手機瀏覽器開同網址即可按 deck／調音量（自製 Macro Deck）。
  - 實作線索：`HttpListener` + 簡單 HTML/JSON API；要處理區網安全（僅監聽區網介面 + 配對碼）。最大工程，建議最後考慮。

---

## 📌 建議實作順序（CP 值）

1. **A2 截圖／錄影鈕** → 順手接 **B2 截圖進塗鴉板**
2. **A1 遊戲模式**（面板定位是遊戲第二螢幕，這顆開關是靈魂）
3. **B1 剪貼簿歷史**（工作效率最有感）
4. **A5 麥克風靜音 + C1 磁碟空間**（小成本高回報）

---

## ✍️ 我的決定／備註

（在這裡寫你自己的取捨、想要的調整、或新的點子）

- 

---

## 🗒 實作紀錄（完成後往這裡加）

| 日期 | 項目 | 版本 | 備註 |
|---|---|---|---|
| 2026-11-12 | 便條（多頁筆記） | v1.2.0.0 | 已完成（本次範圍外，先記錄） |
| 2026-11-12 | 塗鴉板 | v1.2.0.0 | 已完成（存到 圖片\Jelly Panel 塗鴉） |
| 2026-11-12 | 瀏覽器 + Google 搜尋 | v1.2.0.0 | 已完成（YouTube 頁升級） |
| 2026-11-12 | 硬碟讀寫優化 | v1.2.0.0 | 已完成（快取上限 50MB + 啟動清理） |
| 2026-11-12 | A1-A7、B1-B7、C2、C3、C5 | v1.3.0.0 | 全部完成（C1 磁碟監控本來就有；C4 做了狀態型按鈕，滑桿型按鈕未做） |
| 2026-11-12 | Bug-1~5、F1-F5、F7、F8、遊戲 FPS | v1.3.0.0 | FPS 用 Windows.Graphics.Capture 計幀；F6（OBS）依使用者決定不做 |

