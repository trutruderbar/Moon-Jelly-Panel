namespace JellyPanel
{
    static class RemoteCommands
    {
        // A closed list of complete key presses, never caller-supplied key names or scripts.
        public static object[] NavigationKeys(string action)
        {
            switch (action)
            {
                case "up": case "down": case "left": case "right": return new object[] { action };
                case "ok": return new object[] { "enter" };
                case "back": return new object[] { "esc" };
                case "tab": return new object[] { "tab" };
                case "browserback": return new object[] { "alt", "left" };
                case "desktop": return new object[] { "win", "D" };
                case "tasks": return new object[] { "alt", "tab" };
                case "fullscreen": return new object[] { "F11" };
                default: return null;
            }
        }
    }
}
