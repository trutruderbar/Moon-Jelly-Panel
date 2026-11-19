using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using Microsoft.Web.WebView2.WinForms;

namespace JellyPanel
{
    static partial class SmokeTests
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle file, uint code, IntPtr input, int inputLength,
            IntPtr output, int outputLength, out int returned, IntPtr overlapped);

        static void CheckSiteStorage()
        {
            string profile = Path.Combine(Log.Root, "prune-fixture");
            string[] folders = { "Cache", "Service Worker", "IndexedDB" };
            int[] sizesMiB = { 321, 121, 81 };
            for (int i = 0; i < folders.Length; i++)
            {
                string directory = Path.Combine(profile, folders[i]);
                Directory.CreateDirectory(directory);
                using (var file = new FileStream(Path.Combine(directory, "test.bin"), FileMode.CreateNew))
                {
                    int returned;
                    if (!DeviceIoControl(file.SafeFileHandle, 0x900c4 /* FSCTL_SET_SPARSE */, IntPtr.Zero, 0, IntPtr.Zero, 0, out returned, IntPtr.Zero))
                    { Console.WriteLine("Storage size-limit fixture skipped: test volume does not support sparse files."); return; }
                    file.SetLength((long)sizesMiB[i] * 1024 * 1024);
                }
            }
            MainForm.PruneWebViewCache(profile);
            if (File.Exists(Path.Combine(profile, "Cache", "test.bin")) ||
                !File.Exists(Path.Combine(profile, "Service Worker", "test.bin")) || !File.Exists(Path.Combine(profile, "IndexedDB", "test.bin")))
                throw new Exception("Cache cleanup did not preserve site storage");
            Console.WriteLine("Oversized cache exercised; offline worker storage and IndexedDB survived.");
        }

        static async Task DiskUiChecks(MainForm form, WebView2 web)
        {
            CheckSiteStorage();
            var monitor = new SysMonitor();
            long second = Stopwatch.Frequency;
            var first = monitor.VolumesFor("disk-a", second);
            if (!object.ReferenceEquals(first, monitor.VolumesFor("disk-a", 30 * second)))
                throw new Exception("Volume capacity was queried again within 30 seconds");
            var changed = monitor.VolumesFor("disk-b", 30 * second);
            if (object.ReferenceEquals(first, changed) || object.ReferenceEquals(changed, monitor.VolumesFor("disk-b", 60 * second)))
                throw new Exception("Volume change or capacity refresh was missed");
            var sys = (SysMonitor)typeof(MainForm).GetField("sys", Instance).GetValue(form);
            var procs = sys.OnProcs; var stats = sys.OnStats;
            sys.OnProcs = null; sys.OnStats = null;
            try
            {
                await Task.Delay(250);
                await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride",
                    "{\"width\":480,\"height\":360,\"deviceScaleFactor\":1,\"mobile\":false}");
                string reply = await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Runtime.evaluate", Json.Serialize(
                    new Dictionary<string, object> { { "expression", DiskUiScript }, { "awaitPromise", true }, { "returnByValue", true } }));
                var response = Json.Obj(Json.Parse(reply));
                if (response.ContainsKey("exceptionDetails") || !Json.Bool(Json.Obj(response["result"]), "value"))
                    throw new Exception("Disk UI regression: " + reply);
                Console.WriteLine("Disk UI passed: separated process and disk rates, sorting, missing readings, device removal.");
            }
            finally { sys.OnProcs = procs; sys.OnStats = stats; }
            await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.clearDeviceMetricsOverride", "{}");
        }

        const string DiskUiScript = @"(async()=>{
            const {go}=await import('./js/core/router.js'), {live}=await import('./js/core/live.js'), {store}=await import('./js/core/store.js');
            const wait=ms=>new Promise(r=>setTimeout(r,ms)), q=s=>document.querySelector(s), prior=store.get('procs.sort');
            const tab=store.get('monitor.tab'), tabs=()=>q('.monitor-page .seg').querySelectorAll('button');
            const app=(pid,name,read,write,io)=>({pid,name,title:name,image:name,count:1,cpu:1,mem:10,gpu:0,diskRead:read,diskWrite:write,ioRead:io,ioWrite:io});
            try {
                if(live.stats?.disks?.length && !live.stats.disks.some(d=>Number.isFinite(d.read)&&Number.isFinite(d.write)))throw Error('host device rates unavailable after warmup');
                await go('monitor'); tabs()[1].click();
                q('.app-header [data-k=disk]').click();
                const pipe=app(10,'Pipe',0,0,8388608), file=app(11,'File',1024,8192,8192), pending=app(12,'Pending',null,null,0);
                live.emit('procs',[pending,pipe,file]);
                const rows=[...document.querySelectorAll('.app-list .app-row')];
                if(rows.map(r=>r._p.pid).join()!=='11,10,12')throw Error('wrong sort');
                if(rows[0].querySelector('.disk-write').textContent!=='寫 8.0 KiB/s' || !rows[2].querySelector('.disk-write').textContent.includes('—'))throw Error('wrong row rates');
                const card=rows[0].getBoundingClientRect(), rate=rows[0].querySelector('.disk-write').getBoundingClientRect();
                if(rate.width===0 || rate.right>card.right+1 || rate.left<card.left-1)throw Error('compact disk column overflow');
                rows[1].click();
                const values=Object.fromEntries([...document.querySelectorAll('.app-stats .stat')].map(s=>[s.firstChild.textContent,s.lastChild.textContent]));
                if(values['磁碟寫入']!=='0 B/s'||values['程序總 I/O 寫入']!=='8.0 MiB/s')throw Error('mixed detail sources');
                q('.sheet-head [title=關閉]').click(); await wait(300); tabs()[0].click();
                const disks=[{index:876,read:1024,write:null,active:null,volumes:[]}];
                live.emit('stats',{...live.stats,disks}); await wait(450);
                const row=q('.mon-grid .disk');
                if(!row || row.querySelector('.r').textContent!=='讀 1.0 KiB/s' || row.querySelector('.w').textContent!=='寫 —' ||
                    !row.querySelector('.disk-act').hidden) throw Error('missing device values displayed as zero/busy');
                live.emit('stats',{...live.stats,disks:[]}); await wait(450);
                if(q('.mon-grid .disk'))throw Error('removed device remained visible');
                return true;
            } finally {
                store.set('procs.sort',prior); if(tab==='apps')tabs()[1].click();
                if(live.stats)live.emit('stats',live.stats); await go('home');
            }
        })()";

        static Dictionary<int, ProcMonitor.PInfo> AuditTree(ProcMonitor sampler)
        {
            var all = sampler.Snapshot(true);
            int root = Native.GetCurrentProcessId();
            var tree = new Dictionary<int, ProcMonitor.PInfo>();
            foreach (var p in all.Values)
            {
                var at = p;
                for (int depth = 0; depth < 64; depth++)
                {
                    if (at.Pid == root) { tree.Add(p.Pid, p); break; }
                    ProcMonitor.PInfo parent;
                    if (at.Parent == at.Pid || !all.TryGetValue(at.Parent, out parent) || parent.Create > at.Create) break;
                    at = parent;
                }
            }
            if (!tree.ContainsKey(root)) throw new Exception("Audit root disappeared");
            return tree;
        }

        static async Task MeasureDiskScene(ProcMonitor sampler, string label, PerformanceCounter reads, PerformanceCounter writes)
        {
            await Task.Delay(6000);
            var before = AuditTree(sampler);
            var startRead = reads.NextSample(); var startWrite = writes.NextSample();
            var clock = Stopwatch.StartNew();
            var io = new TransferBytes(); var disk = new TransferBytes();
            int newOrReused = 0, gone = 0;
            for (int i = 0; i < 12; i++)
            {
                await Task.Delay(1000);
                var after = AuditTree(sampler);
                foreach (var p in after.Values)
                {
                    ProcMonitor.PInfo old;
                    if (!before.TryGetValue(p.Pid, out old) || old.Create != p.Create) { newOrReused++; continue; }
                    var d = TransferBytes.Delta(p.Disk, old.Disk); var t = TransferBytes.Delta(p.Io, old.Io);
                    if (!d.HasValue || !t.HasValue) throw new Exception("Attribution unavailable during " + label);
                    io += t.Value; disk += d.Value;
                }
                foreach (int pid in before.Keys) if (!after.ContainsKey(pid)) gone++;
                before = after;
            }
            double s = clock.Elapsed.TotalSeconds;
            var wholeRead = CounterSample.Calculate(startRead, reads.NextSample());
            var wholeWrite = CounterSample.Calculate(startWrite, writes.NextSample());
            Console.WriteLine("{0}: {1:F3}s; process I/O read/write {2:F0}/{3:F0} B/s; attributed disk read/write {4:F0}/{5:F0} B/s; all physical disks read/write {6:F0}/{7:F0} B/s; new/reused {8}, gone {9}.",
                label, s, io.Read / s, io.Write / s, disk.Read / s, disk.Write / s, wholeRead, wholeWrite, newOrReused, gone);
        }

        // Opt-in, isolated profile. The only external navigation is a logged-out Google home page.
        static async Task DiskAudit(MainForm form, WebView2 web)
        {
            var sampler = new ProcMonitor();
            using (var reads = new PerformanceCounter("PhysicalDisk", "Disk Read Bytes/sec", "_Total", true))
            using (var writes = new PerformanceCounter("PhysicalDisk", "Disk Write Bytes/sec", "_Total", true))
            {
                await WaitScript(web, "!!document.querySelector('.home-page.on .cup-val')", "audit home ready");
                await MeasureDiskScene(sampler, "Home", reads, writes);
                await web.CoreWebView2.ExecuteScriptAsync(@"(async()=>{await(await import('./js/core/router.js')).go('youtube');
                    await(await import('./js/core/bridge.js')).call('yt.nav',{action:'url',url:'https://www.google.com/'})})()");
                WebView2 browser = null;
                for (int i = 0; i < 100 && (browser == null || browser.CoreWebView2 == null); i++)
                { await Task.Delay(100); browser = (WebView2)typeof(MainForm).GetField("yt", Instance).GetValue(form); }
                if (browser == null || browser.CoreWebView2 == null) throw new Exception("Browser was not initialized for audit");
                await WaitScript(browser, @"['www.google.com','www.google.com.tw'].includes(location.hostname) && document.readyState==='complete' &&
                    !!document.querySelector('textarea[name=q],input[name=q]')", "logged-out Google search page");
                await MeasureDiskScene(sampler, "Google", reads, writes);
                await web.CoreWebView2.ExecuteScriptAsync("(async()=>await(await import('./js/core/router.js')).go('home'))()");
                await WaitScript(web, "!!document.querySelector('.home-page.on') && !document.querySelector('.youtube-page.on')", "audit return home");
                await MeasureDiskScene(sampler, "Home again", reads, writes);
            }
        }
    }
}
