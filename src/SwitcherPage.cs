using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Security;
using System.Web.Script.Serialization;

namespace FennUserSwitcher
{
    internal sealed class SwitcherPage
    {
        private const int PageLength = 4;
        private readonly IWindows windows;
        private readonly JavaScriptSerializer json;
        private readonly Action<string> send;
        private readonly Dictionary<string, string> accountButtons = new Dictionary<string, string>();
        private Snapshot snapshot;
        private string selectedSid, confirmId, notice, lastPage;
        private int offset;
        private bool actionAccepted;

        public bool IsOpen { get; private set; }

        public SwitcherPage(IWindows windows, JavaScriptSerializer json, Action<string> send)
        {
            this.windows = windows;
            this.json = json;
            this.send = send;
        }

        public void Start()
        {
            Send(new { type = "tile", view = Row(8, Icon("users", 23, "accent"), Text("Switch user", "body")) });
            Draw();
        }

        public void Receive(Dictionary<string, object> message)
        {
            switch (Field(message, "type"))
            {
                case "page_open":
                    IsOpen = true;
                    offset = 0;
                    snapshot = null;
                    accountButtons.Clear();
                    ClearSelection();
                    notice = null;
                    actionAccepted = false;
                    Draw();
                    RefreshOpenPage();
                    break;
                case "page_close":
                    IsOpen = false;
                    snapshot = null;
                    accountButtons.Clear();
                    ClearSelection();
                    notice = null;
                    Draw();
                    break;
                case "event":
                    if (IsOpen && !actionAccepted && Field(message, "kind") == "click")
                        Click(Field(message, "id"));
                    break;
            }
        }

        public void RefreshOpenPage()
        {
            if (!IsOpen || actionAccepted) return;
            Read();
            Draw();
        }

        private void Read()
        {
            try { snapshot = windows.ReadAccounts(); }
            catch (Win32Exception) { SetUnavailable(); }
            catch (UnauthorizedAccessException) { SetUnavailable(); }
            catch (SecurityException) { SetUnavailable(); }

            offset = Math.Min(offset, Math.Max(0, (snapshot.Accounts.Count - 1) / PageLength * PageLength));
            if (selectedSid != null && Selected() == null)
            {
                ClearSelection();
                notice = "The selected account is no longer available. Choose another account.";
            }
            else if (selectedSid != null && snapshot.SwitchAccess != SwitchAccess.Available)
            {
                ClearSelection();
            }
        }

        private void SetUnavailable()
        {
            snapshot = new Snapshot { AccountsIncomplete = true, SessionsIncomplete = true,
                SwitchAccess = windows.GetSwitchAccess() };
        }

        private Account Selected()
        {
            return snapshot.Accounts.Find(account => account.Sid == selectedSid && account.Status != AccountStatus.Current);
        }

        private void ClearSelection()
        {
            selectedSid = null;
            confirmId = null;
        }

        private void Click(string id)
        {
            if (id == null) return;
            notice = null;
            if (id == confirmId || id == "windows-sign-in")
            {
                if (id == "windows-sign-in") ClearSelection();
                string requestedSid = selectedSid;
                Read();
                if (snapshot.SwitchAccess == SwitchAccess.Available &&
                    (requestedSid == null || requestedSid == selectedSid))
                    Lock(true);
            }
            else
            {
                switch (id)
                {
                    case "refresh":
                        RefreshOpenPage();
                        return;
                    case "lock":
                        Lock(false);
                        break;
                    case "settings":
                        try { windows.OpenSettings(); }
                        catch (Win32Exception) { notice = "Windows couldn't open Account settings."; }
                        catch (InvalidOperationException) { notice = "Windows couldn't open Account settings."; }
                        break;
                    case "cancel":
                        ClearSelection();
                        break;
                    case "previous":
                        offset = Math.Max(0, offset - PageLength);
                        ClearSelection();
                        break;
                    case "next":
                        if (snapshot != null && offset + PageLength < snapshot.Accounts.Count) offset += PageLength;
                        ClearSelection();
                        break;
                    default:
                        if (snapshot == null || snapshot.SwitchAccess != SwitchAccess.Available) return;
                        var selected = snapshot.Accounts.Skip(offset).Take(PageLength)
                            .FirstOrDefault(account => account.Status != AccountStatus.Current && ButtonId(account) == id);
                        if (selected == null) return;
                        selectedSid = selected.Sid;
                        confirmId = Guid.NewGuid().ToString("N");
                        break;
                }
            }
            if (!actionAccepted) Draw();
        }

        private void Lock(bool switching)
        {
            if (windows.Lock())
            {
                actionAccepted = true;
                Send(new { type = "close_page" });
                return;
            }
            notice = switching
                ? "Windows couldn't open sign-in. Try Ctrl+Alt+Delete and choose Switch user if available."
                : "Windows couldn't lock this desktop. Try Windows key + L.";
        }

        private void Draw()
        {
            var controls = new List<object>
            {
                new { id = "refresh", icon = "arrows-clockwise", tooltip = "Refresh accounts" },
                new { id = "lock", icon = "lock-simple", tooltip = "Lock computer" },
                new { id = "settings", icon = "gear", tooltip = "Windows account settings" },
            };
            var content = new List<object>();
            if (snapshot == null)
            {
                content.Add(Card(Row(10, Icon("arrows-clockwise", 20, "dim"), Text("Loading Windows accounts…", "body"))));
            }
            else
            {
                DrawAccounts(content);
            }

            string line = json.Serialize(new { type = "page", actions = controls,
                view = new { type = "column", gap = 8, scroll = true, children = content } });
            if (line == lastPage) return;
            send(line);
            lastPage = line;
        }

        private void DrawAccounts(List<object> content)
        {
            bool canSwitch = snapshot.SwitchAccess == SwitchAccess.Available;
            var selected = Selected();
            if (notice != null) content.Add(Card(Text(notice, "body", "text", true)));

            switch (snapshot.SwitchAccess)
            {
                case SwitchAccess.HiddenByPolicy:
                    content.Add(Card(Text("Windows policy hides Fast User Switching on this computer.", "body", "text", true)));
                    break;
                case SwitchAccess.NotAtConsole:
                    content.Add(Card(Text("User switching is available from the local Windows desktop.", "body", "text", true)));
                    break;
                case SwitchAccess.PolicyUnavailable:
                    content.Add(Card(Text("Windows could not confirm the account switching policy.", "body", "text", true)));
                    break;
            }

            if (selected != null)
            {
                content.Add(Card(
                    Text("Switch to " + selected.Name, "title", "text", true),
                    Text("Choose this account again at Windows sign-in. Your apps stay open.", "body", "dim", true),
                    Row(8, Button(confirmId, "Open Windows sign-in", "arrow-right", true), Button("cancel", "Cancel"))));
            }

            if (snapshot.AccountsIncomplete)
                content.Add(Text("Windows couldn't retrieve all account information.", "small", "dim", true));
            if (snapshot.SessionsIncomplete)
                content.Add(Text("Windows couldn't read all session information.", "small", "dim", true));
            if (snapshot.Accounts.Count == 0)
                content.Add(Card(Text("No Windows accounts could be listed.", "body", "text", true)));
            else if (snapshot.Accounts.Count == 1 && !snapshot.AccountsIncomplete)
                content.Add(Text("Only one account is shown.", "small", "dim", true));

            var visible = snapshot.Accounts.Skip(offset).Take(PageLength).ToArray();
            windows.LoadPictures(visible);
            foreach (var account in visible)
                content.Add(AccountRow(account, canSwitch));

            if (snapshot.Accounts.Count > PageLength)
            {
                var pagination = new List<object> { Text(
                    String.Format("{0}–{1} of {2}", offset + 1, offset + visible.Length, snapshot.Accounts.Count), "small", "dim"),
                    new { type = "spacer" } };
                if (offset > 0) pagination.Add(Button("previous", "Previous", "caret-left"));
                if (offset + PageLength < snapshot.Accounts.Count) pagination.Add(Button("next", "Next", "caret-right"));
                content.Add(Row(6, pagination.ToArray()));
            }

            if (canSwitch && selected == null)
                content.Add(Button("windows-sign-in", "Open Windows sign-in", "arrow-square-out"));
        }

        private object AccountRow(Account account, bool canSwitch)
        {
            object avatar = account.Picture == null
                ? Icon("user-circle", 34, "dim")
                : (object)new { type = "image", base64 = account.Picture, width = 34, height = 34, rounding = 17 };
            bool current = account.Status == AccountStatus.Current;
            var row = new List<object>
            {
                avatar,
                new { type = "column", gap = 2, children = new[] {
                    Text(account.Name, "body", "text", false, true),
                    Text(StatusLabel(account.Status), "small", current ? "accent" : "dim") } },
                new { type = "spacer" }
            };
            if (current) row.Add(Icon("check-circle", 21, "accent"));
            else if (canSwitch)
                row.Add(Button(ButtonId(account), "Select", "caret-right", account.Sid == selectedSid,
                    "Select " + account.Name));
            return Card(Row(9, row.ToArray()));
        }

        private string ButtonId(Account account)
        {
            string id;
            if (!accountButtons.TryGetValue(account.Sid, out id))
            {
                id = Guid.NewGuid().ToString("N");
                accountButtons.Add(account.Sid, id);
            }
            return id;
        }

        private static string StatusLabel(AccountStatus status)
        {
            switch (status)
            {
                case AccountStatus.Current: return "Current user";
                case AccountStatus.SignedIn: return "Signed in";
                case AccountStatus.SignedOut: return "Not signed in";
                default: return "Status unavailable";
            }
        }

        private static object Text(string text, string size, string color = "text", bool wrap = false, bool bold = false)
        {
            return new { type = "text", text = text, size = size, color = color, wrap = wrap, bold = bold };
        }

        private static object Icon(string name, int size, string color)
        {
            return new { type = "icon", icon = name, size = size, color = color };
        }

        private static object Button(string id, string label, string icon = null, bool primary = false, string tooltip = null)
        {
            return new { type = "button", id = id, label = label, icon = icon, primary = primary, tooltip = tooltip };
        }

        private static object Row(int gap, params object[] children)
        {
            return new { type = "row", align = "center", gap = gap, children = children };
        }

        private static object Card(params object[] children)
        {
            return new { type = "card", padding = 8, gap = 6, children = children };
        }

        private void Send(object message) { send(json.Serialize(message)); }

        public static string Field(Dictionary<string, object> message, string key)
        {
            object value;
            return message.TryGetValue(key, out value) ? value as string : null;
        }
    }
}
