using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace FennUserSwitcher
{
    internal static class Program
    {
        // WinExe avoids a console window. Fenn supplies the standard handles.
        [STAThread]
        private static void Main()
        {
            using (var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8))
            using (var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true })
            using (var dispatcher = new Control())
            {
                var json = new JavaScriptSerializer();
                var page = new SwitcherPage(new WindowsAccounts(), json,
                    delegate(string line) { output.WriteLine(line); });
                if (dispatcher.Handle == IntPtr.Zero) return;
                using (var sessionChanges = new SessionChanges())
                using (var debounce = new System.Windows.Forms.Timer { Interval = 650 })
                using (var poll = new System.Windows.Forms.Timer { Interval = 20000 })
                {
                    debounce.Tick += delegate
                    {
                        debounce.Stop();
                        page.RefreshOpenPage();
                    };
                    sessionChanges.Changed += delegate
                    {
                        if (!page.IsOpen) return;
                        debounce.Stop();
                        debounce.Start();
                    };
                    poll.Tick += delegate { page.RefreshOpenPage(); };

                    page.Start();
                    var reader = new Thread(delegate()
                    {
                        var inputJson = new JavaScriptSerializer();
                        try
                        {
                            string line;
                            while ((line = input.ReadLine()) != null)
                            {
                                Dictionary<string, object> message;
                                try
                                {
                                    message = inputJson.Deserialize<Dictionary<string, object>>(line);
                                }
                                catch (ArgumentException) { continue; }
                                catch (InvalidOperationException) { continue; }
                                if (message == null) continue;

                                var received = message;
                                if (SwitcherPage.Field(received, "type") == "shutdown") break;
                                // Invoke keeps both the application state and the renderer on the UI thread.
                                dispatcher.Invoke((Action)delegate
                                {
                                    page.Receive(received);
                                    poll.Enabled = page.IsOpen;
                                    if (page.IsOpen) sessionChanges.Register();
                                });
                            }
                        }
                        catch (IOException) { }
                        catch (InvalidOperationException) { }
                        finally
                        {
                            try { dispatcher.BeginInvoke((Action)Application.ExitThread); }
                            catch (InvalidOperationException) { }
                        }
                    }) { IsBackground = true, Name = "Fenn messages" };
                    reader.Start();
                    Application.Run();
                }
            }
        }

    }

    internal sealed class SessionChanges : NativeWindow, IDisposable
    {
        private bool registered;
        public event Action Changed;

        public SessionChanges()
        {
            CreateHandle(new CreateParams()); // Hidden top-level HWND for WM_WTSSESSION_CHANGE.
        }

        public void Register()
        {
            if (!registered) registered = Native.WTSRegisterSessionNotification(Handle, 1);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x02b1 && Changed != null) Changed();
            base.WndProc(ref message);
        }

        public void Dispose()
        {
            if (registered) Native.WTSUnRegisterSessionNotification(Handle);
            DestroyHandle();
        }
    }
}
