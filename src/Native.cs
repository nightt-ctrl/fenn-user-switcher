using System;
using System.Runtime.InteropServices;

namespace FennUserSwitcher
{
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct UserInfo20
        {
            public IntPtr Name, FullName, Comment;
            public uint Flags, Rid;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct UserInfo23
        {
            public IntPtr Name, FullName, Comment;
            public uint Flags;
            public IntPtr Sid;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SessionInfo
        {
            public uint Id;
            public IntPtr Station;
            public int State;
        }

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        internal static extern uint NetUserEnum(string server, uint level, uint filter,
            out IntPtr buffer, uint requestedBytes, out uint entries, out uint total, ref uint resume);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        internal static extern uint NetUserGetInfo(string server, string user, uint level, out IntPtr buffer);

        [DllImport("netapi32.dll", ExactSpelling = true)]
        internal static extern uint NetApiBufferFree(IntPtr buffer);

        [DllImport("wtsapi32.dll", SetLastError = true, ExactSpelling = true)]
        internal static extern bool WTSEnumerateSessionsW(IntPtr server, int reserved, int version,
            out IntPtr buffer, out int count);

        [DllImport("wtsapi32.dll", SetLastError = true, ExactSpelling = true)]
        internal static extern bool WTSQuerySessionInformationW(IntPtr server, uint session, int infoClass,
            out IntPtr buffer, out uint bytes);

        [DllImport("wtsapi32.dll", ExactSpelling = true)]
        internal static extern void WTSFreeMemory(IntPtr buffer);

        [DllImport("wtsapi32.dll", SetLastError = true, ExactSpelling = true)]
        internal static extern bool WTSRegisterSessionNotification(IntPtr window, uint flags);

        [DllImport("wtsapi32.dll", SetLastError = true, ExactSpelling = true)]
        internal static extern bool WTSUnRegisterSessionNotification(IntPtr window);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        internal static extern uint WTSGetActiveConsoleSessionId();

        [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
        internal static extern bool LockWorkStation();

        [DllImport("shell32.dll", ExactSpelling = true)]
        internal static extern int SHGetKnownFolderPath(ref Guid folder, uint flags, IntPtr token, out IntPtr path);
    }
}
