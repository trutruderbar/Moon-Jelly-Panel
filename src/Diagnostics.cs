using System;
using System.Collections.Generic;

namespace JellyPanel
{
    sealed class DiagnosticSnapshot
    {
        public string Version, Windows, WebView, StorageError, OcrError, BrightnessError, AudioError, MediaError, Sensors, FpsError;
        public string[] Languages = new string[0];
        public bool StorageWritable, StorageTimedOut, AudioReady, AudioTimedOut, MediaReady, SystemReady, WantFps, FpsCapturing, RemoteOn, RemoteExpired;
        public int Outputs, Inputs, BrightScreens, MediaSessions;
    }

    static class DiagnosticReport
    {
        public static Dictionary<string, object> Build(DiagnosticSnapshot s)
        {
            var rows = new List<object>();
            Action<string, string, string, string, string> add = (id, label, status, detail, fix) => rows.Add(new Dictionary<string, object>
            {
                { "id", id }, { "label", label }, { "status", status }, { "detail", detail }, { "fix", fix }
            });
            add("webview", "WebView2", string.IsNullOrEmpty(s.WebView) ? "error" : "ok", s.WebView ?? "尚未初始化", string.IsNullOrEmpty(s.WebView) ? "安裝或修復 Microsoft Edge WebView2 執行階段後重新開啟。" : null);
            add("storage", "資料儲存", s.StorageTimedOut ? "warn" : s.StorageWritable ? "ok" : "error", s.StorageTimedOut ? "儲存檢查逾時，請稍後重新整理" : s.StorageWritable ? "資料夾可建立、寫入及刪除測試檔" : s.StorageError ?? "無法寫入資料夾", s.StorageTimedOut ? "資料夾或磁碟回應較慢，這次無法確認寫入狀態。" : s.StorageWritable ? null : "確認磁碟空間、資料夾權限及防毒軟體是否阻擋寫入；儲存失敗時請保留視窗。" );
            add("ocr", "文字辨識（OCR）", s.Languages.Length > 0 ? "ok" : "warn", s.Languages.Length > 0 ? string.Join("、", s.Languages) : s.OcrError ?? "未找到可用的辨識語言", s.Languages.Length > 0 ? null : "安裝所需的 Windows OCR 語言套件後重新開啟。" );
            add("brightness", "螢幕亮度", s.BrightScreens > 0 ? "ok" : "warn", s.BrightScreens > 0 ? s.BrightScreens + " 個螢幕支援亮度調整" : s.BrightnessError ?? "未找到支援的螢幕", s.BrightScreens > 0 ? null : "外接螢幕請確認 DDC/CI 已開啟；部分螢幕不支援軟體調整。" );
            add("audio", "音訊裝置", s.AudioTimedOut ? "warn" : !s.AudioReady ? string.IsNullOrEmpty(s.AudioError) ? "info" : "error" : s.Outputs > 0 ? "ok" : "warn", s.AudioReady ? "輸出 " + s.Outputs + " 個、麥克風 " + s.Inputs + " 個" : s.AudioError ?? "音訊服務尚未就緒，請稍後重新整理", !s.AudioReady || s.Outputs == 0 ? "確認音訊裝置及驅動程式已啟用，重新連接後再重新整理。" : null);
            bool mediaOk = s.MediaReady && string.IsNullOrEmpty(s.MediaError);
            add("media", "媒體控制", mediaOk ? "ok" : "warn", mediaOk ? "服務正常，目前 " + s.MediaSessions + " 個媒體工作階段" : s.MediaError ?? "媒體服務尚未就緒", mediaOk ? null : "先啟動播放器並播放內容；若持續無法讀取，請重新開啟面板。" );
            add("monitor", "硬體監控", s.SystemReady ? "ok" : "warn", s.SystemReady ? "監控服務運作中" : "監控服務尚未就緒", s.SystemReady ? null : "首次讀取硬體可能需要時間，請稍候重新整理。" );
            add("sensors", "CPU 溫度與風扇", string.IsNullOrEmpty(s.Sensors) ? "info" : "ok", s.Sensors ?? "未找到額外的感測器來源", string.IsNullOrEmpty(s.Sensors) ? "需要時可開啟 LibreHardwareMonitor 或 OpenHardwareMonitor，再重新整理。" : null);
            add("fps", "程式 FPS（PresentMon）", !s.WantFps ? "info" : !string.IsNullOrEmpty(s.FpsError) ? "warn" : s.FpsCapturing ? "ok" : "info", !s.WantFps ? "已在設定關閉，不會啟動 PresentMon" : s.FpsError ?? (s.FpsCapturing ? "正在讀取前景程式的呈現事件；未收到資料時顯示未取得" : "已開啟，等待遊戲或前景程式"), !s.WantFps || string.IsNullOrEmpty(s.FpsError) ? null : "以系統管理員執行面板，或將帳號加入 Performance Log Users 後重新登入；不使用畫面擷取或螢幕 Hz 代替。" );
            add("remote", "手機遙控", !s.RemoteOn ? "info" : s.RemoteExpired ? "warn" : "ok", !s.RemoteOn ? "已關閉，未開放區網遙控" : s.RemoteExpired ? "配對已到期" : "已啟用，僅接受有效配對的動作", s.RemoteOn && s.RemoteExpired ? "到設定按「重新配對」，再複製新連結到自己的手機。" : null);
            return new Dictionary<string, object> { { "version", s.Version }, { "windows", s.Windows }, { "checkedAt", DateTime.UtcNow.ToString("o") }, { "rows", rows } };
        }
    }
}
