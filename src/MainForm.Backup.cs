using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace JellyPanel
{
    sealed partial class MainForm
    {
        Task<object> ExportBackup()
        {
            using (var dialog = new SaveFileDialog { Filter = "Jelly Panel 備份 (*.jellybackup.json)|*.jellybackup.json", FileName = "JellyPanel-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".jellybackup.json", AddExtension = true })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return Task.FromResult<object>(null);
                var path = dialog.FileName;
                var full = Path.GetFullPath(path);
                foreach (var dataRoot in new[] { DataFiles.ConfigDir, Log.DataDir })
                    if (full.StartsWith(Path.GetFullPath(dataRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("請將備份存到文件、桌面或其他備份資料夾，避免覆寫程式資料");
                return saves.Run(() =>
                {
                    store.Flush();
                    var json = BackupPackage.Create(store.All(), NotesStore.List(), DoodleStore.Load());
                    DataFiles.WriteText(path, json);
                    return new Dictionary<string, object> { { "name", Path.GetFileName(path) } };
                });
            }
        }

        async Task<object> PreviewBackup()
        {
            string path;
            using (var dialog = new OpenFileDialog { Filter = "Jelly Panel 備份 (*.json)|*.json", CheckFileExists = true, Multiselect = false })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return null;
                path = dialog.FileName;
            }
            var package = await Task.Run(() => BackupPackage.Read(path));
            pendingBackup = package;
            backupToken = Guid.NewGuid().ToString("N");
            var preview = package.Preview();
            preview["token"] = backupToken;
            preview["name"] = Path.GetFileName(path);
            return preview;
        }

        async Task<object> ApplyBackup(Dictionary<string, object> args)
        {
            if (pendingBackup == null || Json.Str(args, "token") != backupToken) throw new InvalidOperationException("備份預覽已失效，請重新選擇檔案");
            var package = pendingBackup;
            var changes = package.Changes(store.All(), Json.Bool(args, "settings"), Json.Bool(args, "deck"), Json.Bool(args, "notes"), Json.Bool(args, "drawing"));
            store.Flush();
            store.PauseWrites();
            restoreBusy = true;
            try
            {
                recoveryFolder = (string)await saves.Run(() => (object)BackupRestore.Apply(DataFiles.ConfigDir, changes));
                pendingBackup = null;
                backupToken = null;
                restoredData = true;
                Program.RestartRequested = true;
                BeginInvoke(new Action(Close));
                return new Dictionary<string, object> { { "ok", true }, { "recoveryFolder", recoveryFolder } };
            }
            catch (Exception ex)
            {
                if (File.Exists(Path.Combine(DataFiles.ConfigDir, "restore-pending.json")))
                {
                    restoredData = true; // Never flush the old page over an interrupted restore.
                    BeginInvoke(new Action(() =>
                    {
                        MessageBox.Show(this, ex.Message + "\n\n程式將結束；修正磁碟問題後重新開啟，會自動恢復還原前資料。", "Jelly Panel", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        Close();
                    }));
                }
                else store.ResumeWrites();
                throw;
            }
            finally { restoreBusy = false; }
        }
    }
}
