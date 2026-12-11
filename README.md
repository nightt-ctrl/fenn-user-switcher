# User Switcher for Fenn

![User Switcher icon](assets/user-switcher.svg)

View your Windows accounts and move between them through the Windows sign-in screen. Your current session stays open, including its apps, files and background processes.

The Fenn page shows display names, available profile pictures and session status. Select an account and choose **Open Windows sign-in**. If Windows first shows the lock screen, dismiss it, then select the account from the lower-left list or choose **Other user** if available. Authenticate in Windows. Follow the same steps to return to your original account. The header also has controls to refresh the list, lock the computer and open **Settings → Accounts → Your info**.

## Install

Requires Fenn with plugin protocol v1, 64-bit Windows 10 or 11, and the Windows .NET Framework 4.x runtime. Fenn 0.7.0 on Windows 11 was used for the local startup check. The included executable runs as the same user as Fenn and has no third-party dependencies.

1. Extract the distribution ZIP into `%APPDATA%\Fenn\plugins\user-switcher`. Check that `plugin.toml` and `bin\UserSwitcher.exe` are both within that folder.
2. For an unpacked copy, enable **Plugin dev mode** in Fenn Settings. Open the notch and find **User Switcher** in the grid. If your build restricts local plugins, use a development build and the [Fenn developer instructions](https://fenn.click/docs/develop).
3. Open the tile. Use the pencil in Fenn's grid to move or resize it.

A marketplace release is installed from Fenn's listing after review. To remove a local copy, remove the plugin folder. The plugin keeps no account inventory on disk.

### Hide accounts from the panel

To hide specific local accounts, put one Windows security identifier (SID) per line in `%APPDATA%\Fenn\plugin-data\user-switcher\hidden-accounts.txt`. In PowerShell, use `Get-LocalUser -Name 'account-name' | Select-Object -ExpandProperty SID` to find the SID. Click **Refresh** after editing the file. This optional display preference is local to your Fenn profile. It leaves the current account visible and does not affect Windows sign-in.

## Account status

| Label | Meaning |
| --- | --- |
| Current user | The account running this copy of Fenn. |
| Signed in | Windows reported a matching session, including disconnected sessions. |
| Not signed in | The readable session inventory contained no matching session. |
| Status unavailable | Windows denied session information or returned an incomplete or ambiguous result. |

The page refreshes when opened, when Windows sends a session-change notification, and every 20 seconds while visible as a backup. The plugin keeps one process and does no periodic work while the page is closed. Fenn draws the panel, hover states, transitions and theme colors.

## Build and package

From the plugin folder, run `powershell.exe -NoProfile -File .\build.ps1 -Test`. This uses the Windows .NET Framework C# compiler to rebuild `bin\UserSwitcher.exe` and run the automated tests. Run without `-Test` to build only.

To make an installation ZIP with the manifest at its root, run the following from the plugin folder.

```powershell
Compress-Archive -Path .\* -DestinationPath ..\user-switcher-1.0.1.zip -Force
```

For marketplace submission, commit the unpacked folder, including the compiled executable, to a public GitHub repository. Give Fenn the URL for the directory that contains `plugin.toml`. Use the title, category, icon and listing text in [MARKETPLACE.md](MARKETPLACE.md). [Fenn publishing instructions](https://fenn.click/docs/publish)

## Privacy and known limitations

- Windows owns account selection and authentication. A selection in Fenn identifies the intended account and opens the secure sign-in flow. Windows requires the final account selection there, and can hide or restrict the choices on managed devices. The plugin uses `LockWorkStation` for this handoff and never signs anyone out, disconnects another session, changes policy or handles credentials.
- The list covers enabled local user accounts, including Microsoft accounts with local Windows identities, and the current account. It skips disabled accounts and reserved system identities. Windows can report only part of the session inventory to a standard user. Domain and Microsoft Entra accounts can be available via **Other user** even when absent from the list. An organization can create service-only identities using ordinary local users, which Windows does not distinguish from interactive users in the enumeration used here.
- Profile pictures use readable Windows-generated public account tiles where present. The registry layout is a best-effort cache convention. A person icon appears when a photo is absent, blocked or unreadable.
- Account labels, session badges and thumbnail bytes used for rendering stay on this computer. The plugin has no network calls, telemetry or persistent account cache. It does not send account SIDs, session IDs, image paths or sign-in email addresses to Fenn.
- The switch handoff is available on the local Windows console. If Windows shows only the current user, use the Windows account menu or **Ctrl+Alt+Delete → Switch user** if present.
- The distribution contains an unsigned executable. Windows or organization policy can restrict running unsigned applications.

## Credits

Tested by [https://fenn.click/u/itznico18](https://fenn.click/u/itznico18) (nicowookie. on discord)
