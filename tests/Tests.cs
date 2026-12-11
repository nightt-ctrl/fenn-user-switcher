using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;

namespace FennUserSwitcher
{
    internal static class Tests
    {
        private static void Main()
        {
            Lifecycle();
            AccountSelection();
            FailedAndRestrictedSwitching();
            Pagination();
            Console.WriteLine("Passed: lifecycle, account selection, denied access, failed actions, pagination.");
        }

        private static void Lifecycle()
        {
            var fixture = new Fixture();
            fixture.Page.Start();
            Check(fixture.Output.Count == 2 && fixture.Has("Loading Windows accounts"), "loading");
            fixture.Click("lock");
            Check(fixture.Windows.Locks == 0, "hidden page action");
            fixture.Open();
            Check(fixture.Has("Only one account") && fixture.Has("Current user") &&
                fixture.Has("check-circle") && fixture.Has("user-circle"), "one user with avatar fallback");
            int frames = fixture.Output.Count;
            fixture.Page.RefreshOpenPage();
            Check(fixture.Output.Count == frames, "unchanged refresh should preserve the view");
            fixture.Click("settings");
            Check(fixture.Windows.Settings == 1, "open account settings");
            fixture.Receive("page_close");
            int reads = fixture.Windows.Reads;
            fixture.Page.RefreshOpenPage();
            Check(fixture.Windows.Reads == reads, "closed page does not poll");
        }

        private static void AccountSelection()
        {
            var fixture = new Fixture();
            fixture.Windows.Accounts.Add(Other("test-private-sid", "Zoë", AccountStatus.SignedIn));
            fixture.Windows.Accounts.Add(Other("other-private-sid", "Ren", AccountStatus.SignedOut));
            fixture.Open();
            Check(fixture.Has("Signed in") && fixture.Has("Not signed in") &&
                !fixture.Has("private-sid"), "signed-in, signed-out, and private IDs");
            var select = fixture.FindButton("Select", "Select Zoë");
            fixture.Click(select);
            Check(fixture.Has("Switch to Zoë") && fixture.Windows.Locks == 0, "selection is reversible");
            var confirm = fixture.FindButton("Open Windows sign-in");
            fixture.Click("cancel");
            fixture.Click(confirm);
            Check(fixture.Windows.Locks == 0, "stale confirmation");
            fixture.Click(select);
            confirm = fixture.FindButton("Open Windows sign-in");
            fixture.Click(confirm);
            fixture.Click("windows-sign-in");
            Check(fixture.Windows.Locks == 1 && fixture.Has("close_page"), "one native handoff");
        }

        private static void FailedAndRestrictedSwitching()
        {
            var fixture = new Fixture();
            var target = Other("blocked", "Mika", AccountStatus.Unknown);
            fixture.Windows.Accounts.Add(target);
            fixture.Windows.SessionError = true;
            fixture.Open();
            Check(fixture.Has("Status unavailable") && fixture.Has("couldn't read all session"), "partial session information");
            fixture.Click(fixture.FindButton("Select", "Select Mika"));
            var confirm = fixture.FindButton("Open Windows sign-in");
            fixture.Windows.Accounts.Remove(target);
            fixture.Click(confirm);
            Check(fixture.Windows.Locks == 0 && fixture.Has("no longer available"), "selected account disappeared");

            fixture.Windows.Access = SwitchAccess.HiddenByPolicy;
            fixture.Click("windows-sign-in");
            Check(fixture.Windows.Locks == 0 && fixture.Has("policy hides Fast User Switching"), "policy recheck");
            fixture.Windows.Access = SwitchAccess.NotAtConsole;
            fixture.Click("refresh");
            Check(!fixture.Has("windows-sign-in") && fixture.Has("local Windows desktop"), "remote desktop");
            fixture.Windows.Access = SwitchAccess.Available;
            fixture.Windows.AllowLock = false;
            fixture.Click("refresh");
            fixture.Click("windows-sign-in");
            Check(fixture.Windows.Locks == 1 && fixture.Has("couldn't open sign-in"), "native failure message");
            fixture.Click("lock");
            Check(fixture.Windows.Locks == 2 && fixture.Has("couldn't lock this desktop"), "lock failure message");
        }

        private static void Pagination()
        {
            var fixture = new Fixture();
            for (int i = 1; i <= 5; i++) fixture.Windows.Accounts.Add(Other("sid" + i, "Account " + i, AccountStatus.SignedOut));
            fixture.Open();
            var first = fixture.FindButton("Select", "Select Account 1");
            fixture.Click("next");
            fixture.Click(first);
            Check(fixture.Has("Account 5") && !fixture.Has("Switch to Account 1"), "ignore previous-page id");
            fixture.Click("previous");
            Check(fixture.FindButton("Select", "Select Account 1") == first, "stable button ids");
        }

        private static Account Other(string sid, string name, AccountStatus status)
        {
            return new Account { Sid = sid, Name = name, Status = status };
        }

        private static void Check(bool condition, string test)
        {
            if (!condition) throw new InvalidOperationException(test);
        }

        private sealed class Fixture
        {
            public readonly List<string> Output = new List<string>();
            public readonly FakeWindows Windows = new FakeWindows();
            public readonly SwitcherPage Page;
            private readonly JavaScriptSerializer json = new JavaScriptSerializer();

            public Fixture() { Page = new SwitcherPage(Windows, json, Output.Add); }
            public bool Has(string value) { return Output.Last().Contains(json.Serialize(value).Trim('"')); }
            public void Open() { Receive("page_open"); }
            public void Click(string id) { Receive("event", id); }
            public void Receive(string type, string id = null)
            {
                Page.Receive(new Dictionary<string, object> { { "type", type }, { "kind", "click" }, { "id", id } });
            }

            public string FindButton(string label, string tooltip = null)
            {
                return Descendants(json.DeserializeObject(Output.Last()))
                    .Where(node => SwitcherPage.Field(node, "type") == "button" &&
                        SwitcherPage.Field(node, "label") == label &&
                        (tooltip == null || SwitcherPage.Field(node, "tooltip") == tooltip))
                    .Select(node => SwitcherPage.Field(node, "id")).Single();
            }

            private static IEnumerable<Dictionary<string, object>> Descendants(object node)
            {
                var obj = node as Dictionary<string, object>;
                if (obj != null)
                {
                    yield return obj;
                    foreach (var child in obj.Values.SelectMany(Descendants))
                        yield return child;
                }
                var arr = node as object[];
                if (arr != null)
                    foreach (var child in arr.SelectMany(Descendants))
                        yield return child;
            }
        }

        private sealed class FakeWindows : IWindows
        {
            public readonly List<Account> Accounts = new List<Account> { Other("current", "Local user", AccountStatus.Current) };
            public SwitchAccess Access = SwitchAccess.Available;
            public bool SessionError, AllowLock = true;
            public int Reads, Locks, Settings;

            public Snapshot ReadAccounts()
            {
                Reads++;
                var snapshot = new Snapshot { SwitchAccess = Access, SessionsIncomplete = SessionError };
                snapshot.Accounts.AddRange(Accounts);
                return snapshot;
            }

            public SwitchAccess GetSwitchAccess() { return Access; }
            public bool Lock() { Locks++; return AllowLock; }
            public void OpenSettings() { Settings++; }
            public void LoadPictures(IEnumerable<Account> accounts) { }
        }
    }
}
