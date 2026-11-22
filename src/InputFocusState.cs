namespace JellyPanel
{
    sealed class InputFocusState
    {
        public bool PanelText, PanelKeyboard, BrowserText, BrowserKeyboard;
        public bool Active { get { return PanelText || PanelKeyboard || BrowserText || BrowserKeyboard; } }
        public void ClearBrowser() { BrowserText = BrowserKeyboard = false; }
        public void Clear() { PanelText = PanelKeyboard = false; ClearBrowser(); }
    }
}
