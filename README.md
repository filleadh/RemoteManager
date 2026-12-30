# Remote Manager

A small tabbed SSH + RDP connection manager for Windows, similar to mRemoteNG, PuTTY and SecureCRT.

**Version:** 1.0.1

**Build:** 20261203.1

## Features

- **Connection tree** with groups and sub-groups, filtering, and drag-and-drop to move items between groups.
- **Inherited settings.** The top-level folder holds the global defaults. Any group or connection can override any
  setting, and every row in the Properties dialog has its own **Inherit** box. Inheritable settings are:
  username, domain, password, SSH key, terminal font, size, colours, TERM and scrollback, and RDP resize mode,
  colour depth, redirection and admin session.
- **Protocol badges:** SSH and RDP are labeled directly in the connection tree and tabs. Groups can have colors.
- **Sessions:** connections expand to show their open sessions and status. Select a connection or session to switch
  tabs; multiple sessions to the same host are supported. Middle-click closes a tab. Right-clicking a tab gives you
  reconnect, disconnect, open another session, close, and close others. Hidden tabs stay connected.
  - Connected sessions use normal text and green status indicators.
  - Connecting, disconnected and failed sessions are bold italic and dimmed, with yellow or red status indicators.
  - SSH transport loss and RDP disconnects update the session state and remove the active green indicator promptly.
- **Application properties:** view the app data, known-hosts and WebView2 paths, plus configured SSH key locations.
- **Disconnect behavior:** each connection can be set to close its tab when the session disconnects.
- **SSH** uses SSH.NET for the connection and xterm.js for terminal emulation (xterm.js is the emulator VS Code uses).
  It supports xterm-256color, true colour, mouse reporting, alternate screen, UTF-8, bracketed paste, vim, htop
  and tmux.
  - Password, OpenSSH private key (with passphrase) and keyboard-interactive (MFA) logins.
  - Password prompts are masked locally. You can choose to prompt for a password each time; saved passwords are
    never automatically returned to server-defined keyboard-interactive prompts.
  - Host keys are trusted on first use and remembered. You get a warning if a host key changes.
  - PuTTY-style clipboard: select to copy, right-click to paste. Ctrl+Shift+C and Ctrl+Shift+V also copy and paste.
  - When the session closes, press **Enter** in the tab to reconnect.
- **RDP** uses the Remote Desktop ActiveX control built into Windows, the same engine as mstsc. It supports NLA,
  clipboard, drive and printer redirection, and admin sessions. Windows shortcuts stay on the local PC by default;
  they can optionally be sent to the remote PC from **RDP display → Windows shortcuts**.
- **Resizing without reconnecting:**
  - SSH sends an SSH `window-change` request on the existing channel, so the remote shell gets SIGWINCH and redraws.
  - RDP in **Dynamic** mode (the default) calls `UpdateSessionDisplaySettings`, which changes the remote resolution
    inside the live session. This needs the server to be Windows Server 2012 R2 / Windows 8.1 or later. Older servers
    or temporarily unavailable display channels fall back to SmartSize (scaling). Dynamic resizing is retried when
    the session is resized or shown again. You can also choose SmartSize or Fixed for each group or connection.
- **Quick connect box:** type `user@host:port` and press Enter.

## Where data is stored

| File | Contents |
|---|---|
| `%APPDATA%\RemoteManager\connections.json` | Groups, connections and settings. Each save keeps the previous version as `.bak`. |
| `%APPDATA%\RemoteManager\known_hosts.json` | Trusted SSH host-key fingerprints |
| `%LOCALAPPDATA%\RemoteManager\WebView2` | Terminal browser profile |

Passwords are encrypted with Windows DPAPI for the current Windows user. They can't be decrypted under another
account or on another PC. If you copy `connections.json` to another machine, re-enter the passwords there.

## Requirements

- Windows 10 or 11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build the app. Visual Studio 2022 also works.
- Microsoft Edge WebView2 Runtime. Windows 10 and 11 already include it.

## Build and run

```powershell
cd RemoteManager
dotnet build -c Release
dotnet run
```

On the first build, the project downloads three pinned xterm.js files (`@xterm/xterm` 5.5.0 and `@xterm/addon-fit`
0.10.0, MIT licence) from cdn.jsdelivr.net into `Terminal\vendor`. After that the app runs without internet access.
If your network blocks jsDelivr, download those three files manually into `Terminal\vendor`:

- `xterm.js`
- `xterm.css`
- `addon-fit.js`

From the project directory, publish a single folder you can copy to other PCs:

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -o publish
```

## License

Remote Manager is licensed under the [MIT License](LICENSE).

## Notes and limits

- PuTTY `.ppk` keys must first be converted to OpenSSH format in PuTTYgen (Conversions → Export OpenSSH key).
- An RDP certificate prompt from the server appears as the standard Windows dialog.
- In RDP, Windows shortcuts such as `Win+Shift+S` stay on this PC by default. To send them to the remote PC,
  change **Windows shortcuts** under **RDP display**. With local routing, `Alt+Home` opens the remote Start menu.
- Changes to a connection's settings apply the next time you connect or reconnect.
