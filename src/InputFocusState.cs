namespace JellyPanel
{
    sealed class InputFocusState
    {
        public bool PanelText, BrowserText, BrowserKeyboard;
        public bool Active { get { return PanelText || BrowserText || BrowserKeyboard; } }
        public void ClearBrowser() { BrowserText = BrowserKeyboard = false; }
        public void Clear() { PanelText = false; ClearBrowser(); }
    }
}
