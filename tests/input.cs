namespace JellyPanel
{
    static partial class NativeTests
    {
        static void InputFocusChecks()
        {
            var state = new InputFocusState();
            Check(!state.Active, "a touch-only panel must not request keyboard activation by default");
            state.PanelText = true; state.BrowserText = true;
            state.BrowserText = false;
            Check(state.Active, "a browser blur must not cancel a panel text field");
            state.PanelText = false; state.BrowserKeyboard = true;
            Check(state.Active, "explicit browser keyboard mode must accept focus without a text field");
            state.PanelText = true; state.ClearBrowser();
            Check(state.Active && state.PanelText && !state.BrowserKeyboard && !state.BrowserText, "hiding the browser must preserve panel text input");
            state.Clear();
            Check(!state.Active, "deactivating the panel must release every temporary input scope");
            state.PanelKeyboard = true; state.BrowserKeyboard = true;
            state.ClearBrowser();
            Check(state.Active && !state.BrowserKeyboard, "switching from the browser to the dock must keep deliberate panel keyboard focus");
            state.Clear();
            Check(!state.Active && !state.PanelKeyboard, "deactivation must clear deliberate panel keyboard focus");
        }
    }
}
