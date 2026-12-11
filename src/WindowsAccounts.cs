using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;

namespace FennUserSwitcher
{
    internal enum AccountStatus { Current, SignedIn, SignedOut, Unknown }
    internal enum SwitchAccess { Available, HiddenByPolicy, NotAtConsole, PolicyUnavailable }

    internal sealed class Account
    {
        public string Sid, Name, Picture;
        public AccountStatus Status;
    }

    internal sealed class Snapshot
    {
        public readonly List<Account> Accounts = new List<Account>();
        public bool AccountsIncomplete, SessionsIncomplete;
        public SwitchAccess SwitchAccess;
    }

    internal interface IWindows
    {
        Snapshot ReadAccounts();
        void LoadPictures(IEnumerable<Account> accounts);
        SwitchAccess GetSwitchAccess();
        bool Lock();
        void OpenSettings();
    }

    internal sealed class WindowsAccounts : IWindows
    {
        private const uint FilterNormalAccount = 2;
        private const uint AccountDisabled = 2;
        private const uint MoreData = 234;
        private const uint CurrentSession = 0xffffffff;
        private const string LogonPolicy = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";
        private readonly uint sessionId;
        private readonly string currentSid;
        private readonly AccountPictures pictures = new AccountPictures();

        public WindowsAccounts()
        {
            using (var process = Process.GetCurrentProcess())
                sessionId = (uint)process.SessionId;
            using (var identity = WindowsIdentity.GetCurrent())
                currentSid = identity.User.Value;
        }

        public Snapshot ReadAccounts()
        {
            var snapshot = new Snapshot { SwitchAccess = GetSwitchAccess() };
            var localAccounts = new Dictionary<string, Account>(StringComparer.OrdinalIgnoreCase);
            try
            {
                ReadLocalAccounts(localAccounts, snapshot);
            }
            catch (Win32Exception)
            {
                snapshot.AccountsIncomplete = true;
            }

            var current = snapshot.Accounts.FirstOrDefault(account => account.Sid == currentSid);
            if (current == null && IsInteractiveSid(currentSid))
            {
                // A managed identity, or the current account if the local SAM cannot be read.
                string name;
                if (!QuerySessionString(CurrentSession, 5, out name) || String.IsNullOrWhiteSpace(name))
                    name = "This Windows account";
                current = new Account { Sid = currentSid, Name = DisplayName(name) };
                snapshot.Accounts.Add(current);
            }

            var signedIn = ReadSessions(localAccounts, snapshot);
            foreach (var account in snapshot.Accounts)
            {
                account.Status = account == current ? AccountStatus.Current
                    : signedIn.Contains(account.Sid) ? AccountStatus.SignedIn
                    : snapshot.SessionsIncomplete ? AccountStatus.Unknown
                    : AccountStatus.SignedOut;
            }

            var hidden = ReadHiddenAccounts();
            snapshot.Accounts.RemoveAll(account => account != current && hidden.Contains(account.Sid));
            snapshot.Accounts.Sort((a, b) =>
            {
                int status = a.Status.CompareTo(b.Status);
                if (status != 0) return status;
                int name = StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
                return name != 0 ? name : StringComparer.Ordinal.Compare(a.Sid, b.Sid);
            });
            return snapshot;
        }

        private static HashSet<string> ReadHiddenAccounts()
        {
            var hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string dataDirectory = Environment.GetEnvironmentVariable("FENN_DATA_DIR");
            if (String.IsNullOrEmpty(dataDirectory)) return hidden;

            // Per-profile display preference. Re-read with each snapshot so Refresh applies changes.
            try
            {
                string path = Path.Combine(dataDirectory, "hidden-accounts.txt");
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                {
                    if (file.Length > 65536) return hidden;
                    using (var reader = new StreamReader(file))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            string sid = line.Trim();
                            if (sid.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)) hidden.Add(sid);
                        }
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            return hidden;
        }

        public void LoadPictures(IEnumerable<Account> accounts)
        {
            foreach (var account in accounts)
                if (account.Picture == null)
                    account.Picture = pictures.Read(account.Sid);
        }

        private static void ReadLocalAccounts(Dictionary<string, Account> local, Snapshot snapshot)
        {
            uint resume = 0;
            uint result;
            do
            {
                IntPtr buffer;
                uint count, total;
                uint previous = resume;
                result = Native.NetUserEnum(null, 20, FilterNormalAccount, out buffer,
                    UInt32.MaxValue, out count, out total, ref resume);
                try
                {
                    if (result != 0 && result != MoreData)
                        throw new Win32Exception((int)result);

                    int size = Marshal.SizeOf(typeof(Native.UserInfo20));
                    for (int index = 0; index < count; index++)
                    {
                        var user = (Native.UserInfo20)Marshal.PtrToStructure(
                            IntPtr.Add(buffer, index * size), typeof(Native.UserInfo20));
                        if ((user.Flags & AccountDisabled) != 0 || IsReservedRid(user.Rid))
                            continue;

                        string name = Marshal.PtrToStringUni(user.Name);
                        if (String.IsNullOrWhiteSpace(name) || local.ContainsKey(name))
                            continue;

                        string sid = ReadLocalSid(name);
                        if (sid == null)
                        {
                            snapshot.AccountsIncomplete = true;
                            continue;
                        }

                        string fullName = Marshal.PtrToStringUni(user.FullName);
                        var account = new Account { Sid = sid, Name = DisplayName(
                            String.IsNullOrWhiteSpace(fullName) ? name : fullName) };
                        local.Add(name, account);
                        snapshot.Accounts.Add(account);
                    }
                }
                finally
                {
                    if (buffer != IntPtr.Zero) Native.NetApiBufferFree(buffer);
                }
                if (result == MoreData && (count == 0 || previous == resume))
                    throw new Win32Exception((int)result);
            }
            while (result == MoreData);
        }

        private static string ReadLocalSid(string name)
        {
            IntPtr buffer;
            uint result = Native.NetUserGetInfo(null, name, 23, out buffer);
            try
            {
                if (result != 0 || buffer == IntPtr.Zero) return null;
                var user = (Native.UserInfo23)Marshal.PtrToStructure(buffer, typeof(Native.UserInfo23));
                if ((user.Flags & AccountDisabled) != 0 || user.Sid == IntPtr.Zero) return null;
                return new SecurityIdentifier(user.Sid).Value;
            }
            finally
            {
                if (buffer != IntPtr.Zero) Native.NetApiBufferFree(buffer);
            }
        }

        private HashSet<string> ReadSessions(Dictionary<string, Account> local, Snapshot snapshot)
        {
            var signedIn = new HashSet<string>(StringComparer.Ordinal);
            IntPtr buffer;
            int count;
            if (!Native.WTSEnumerateSessionsW(IntPtr.Zero, 0, 1, out buffer, out count))
            {
                snapshot.SessionsIncomplete = true;
                return signedIn;
            }
            try
            {
                int size = Marshal.SizeOf(typeof(Native.SessionInfo));
                var visibleSessions = new HashSet<uint>();
                for (int index = 0; index < count; index++)
                {
                    var session = (Native.SessionInfo)Marshal.PtrToStructure(
                        IntPtr.Add(buffer, index * size), typeof(Native.SessionInfo));
                    visibleSessions.Add(session.Id);
                    if (session.Id == 0 || session.Id == sessionId || session.State == 6 ||
                        session.State == 7 || session.State == 8) continue; // listener, reset, down

                    string name, domain;
                    if (!QuerySessionString(session.Id, 5, out name))
                    {
                        snapshot.SessionsIncomplete = true;
                        continue;
                    }
                    if (String.IsNullOrWhiteSpace(name)) continue;
                    if (!QuerySessionString(session.Id, 7, out domain) || String.IsNullOrWhiteSpace(domain))
                    {
                        snapshot.SessionsIncomplete = true;
                        continue;
                    }

                    Account account;
                    if (String.Equals(domain, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (local.TryGetValue(name, out account)) signedIn.Add(account.Sid);
                    }
                    else if (String.Equals(domain, "MicrosoftAccount", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            // Windows can report a Microsoft identity instead of its local alias.
                            var sid = (SecurityIdentifier)new NTAccount(domain, name)
                                .Translate(typeof(SecurityIdentifier));
                            if (snapshot.Accounts.Any(entry => entry.Sid == sid.Value))
                                signedIn.Add(sid.Value);
                            else
                                snapshot.SessionsIncomplete = true;
                        }
                        catch (IdentityNotMappedException)
                        {
                            snapshot.SessionsIncomplete = true;
                        }
                        catch (Win32Exception)
                        {
                            snapshot.SessionsIncomplete = true;
                        }
                    }
                }
                if (!visibleSessions.Contains(sessionId) ||
                    (!snapshot.SessionsIncomplete && snapshot.Accounts.Count > signedIn.Count + 1 &&
                        HasUnlistedProcessSession(visibleSessions)))
                    snapshot.SessionsIncomplete = true;
            }
            finally
            {
                Native.WTSFreeMemory(buffer);
            }
            return signedIn;
        }

        // WTS can omit sessions outside the caller's permissions. Compare session IDs only,
        // without reading another process's identity or treating it as proof of a user logon.
        private static bool HasUnlistedProcessSession(HashSet<uint> visible)
        {
            Process[] processes;
            try { processes = Process.GetProcesses(); }
            catch (Win32Exception) { return true; }

            try
            {
                foreach (var process in processes)
                {
                    int id;
                    try { id = process.SessionId; }
                    catch (InvalidOperationException) { continue; } // Process exited during the snapshot.
                    catch (Win32Exception) { return true; }
                    if (id > 0 && !visible.Contains((uint)id)) return true;
                }
                return false;
            }
            finally
            {
                foreach (var process in processes) process.Dispose();
            }
        }

        private static bool QuerySessionString(uint session, int infoClass, out string value)
        {
            value = null;
            IntPtr buffer;
            uint bytes;
            if (!Native.WTSQuerySessionInformationW(IntPtr.Zero, session, infoClass, out buffer, out bytes))
                return false;
            try
            {
                if (buffer != IntPtr.Zero && bytes >= 2)
                    value = Marshal.PtrToStringUni(buffer, (int)(bytes / 2)).TrimEnd('\0');
                return true;
            }
            finally
            {
                Native.WTSFreeMemory(buffer);
            }
        }

        private static bool IsReservedRid(uint rid)
        {
            // Keep the real Administrator account when enabled. Exclude Guest and serviced built-ins.
            return rid < 500 || (rid > 500 && rid < 1000);
        }

        private static bool IsInteractiveSid(string sid)
        {
            if (sid.StartsWith("S-1-12-1-", StringComparison.Ordinal)) return true;
            uint rid;
            return sid.StartsWith("S-1-5-21-", StringComparison.Ordinal) &&
                UInt32.TryParse(sid.Substring(sid.LastIndexOf('-') + 1), out rid) && !IsReservedRid(rid);
        }

        internal static string DisplayName(string name)
        {
            // Keep account aliases usable while avoiding email addresses from Microsoft sign-in.
            int at = name.IndexOf('@');
            if (at > 0) name = name.Substring(0, at);
            name = new string(name.Where(c => !Char.IsControl(c) && c != '\u202E' &&
                c != '\u202D' && c != '\u202A' && c != '\u202B' && c != '\u202C' &&
                !(c >= '\u2066' && c <= '\u2069')).ToArray()).Trim();
            return name.Length == 0 ? "Windows account" : name;
        }

        public SwitchAccess GetSwitchAccess()
        {
            if (sessionId == 0 || sessionId != Native.WTSGetActiveConsoleSessionId() ||
                System.Windows.Forms.SystemInformation.TerminalServerSession)
                return SwitchAccess.NotAtConsole;

            try
            {
                using (var policy = Registry.LocalMachine.OpenSubKey(LogonPolicy))
                {
                    object hidden = policy == null ? null : policy.GetValue("HideFastUserSwitching");
                    if (hidden is int && (int)hidden == 1) return SwitchAccess.HiddenByPolicy;
                    if (hidden != null && !(hidden is int)) return SwitchAccess.PolicyUnavailable;
                }
                return SwitchAccess.Available;
            }
            catch (UnauthorizedAccessException) { return SwitchAccess.PolicyUnavailable; }
            catch (SecurityException) { return SwitchAccess.PolicyUnavailable; }
            catch (System.IO.IOException) { return SwitchAccess.PolicyUnavailable; }
        }

        public bool Lock() { return Native.LockWorkStation(); }

        public void OpenSettings()
        {
            using (Process.Start(new ProcessStartInfo("ms-settings:yourinfo") { UseShellExecute = true }))
            {
            }
        }
    }
}
