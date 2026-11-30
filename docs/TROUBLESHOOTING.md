# Troubleshooting

Logs: `%LOCALAPPDATA%\SpamFilter\logs` (**Settings → Diagnostics → Open log folder**). Set the level to *Debug*
temporarily for detailed per-message entries; logs never contain addresses, subjects or message text.
Start-up errors that happen before logging is configured go to `startup-errors.log` in the same folder.

| Symptom | Cause and fix |
|---|---|
| No **Spam Filter** group in Outlook | *File → Options → Add-ins → Manage: COM Add-ins → Go*: tick **Spam Filter**. If it is listed under *Disabled Items*, enable it there. Check `HKCU\Software\Microsoft\Office\Outlook\Addins\SpamFilter.Outlook` has `LoadBehavior = 3`. Organisation policies that block add-ins take precedence; ask your administrator. |
| Outlook reports the add-in could not be loaded / "not trusted" | Make sure the MSI (not a copied folder) installed it: the inclusion-list entry under `HKCU\Software\Microsoft\VSTO\Security\Inclusion` must point to the installed `.vsto` file. Repair: `msiexec /fa SpamFilterForOutlook-<version>.msi`. For VSTO loader details set the environment variable `VSTO_LOGALERTS=1` and restart Outlook. |
| Installer: ".NET Framework 4.8 required" | Install .NET Framework 4.8 (Windows Update) and run the MSI again. |
| Installer: "Visual Studio 2010 Tools for Office Runtime required" | Install the runtime from <https://aka.ms/VSTORuntimeDownload>. |
| Installer: "Classic Microsoft Outlook was not found" | Install classic Outlook (Microsoft 365 Apps / Office). The new Outlook for Windows cannot host add-ins. |
| Ribbon buttons say "The spam filter could not start" | See `startup-errors.log`. A damaged database is replaced automatically and kept as `spamfilter.db.corrupt-<time>`; a database created by a *newer* version is refused — install the newer version again. |
| Nothing is moved | Audit-only mode is on by default (**Settings → General**). In Statistics, mode shows "Audit only". |
| Spam is detected but stays in the inbox | The account has no detectable junk folder: choose one in **Settings → Accounts**. Moves are retried 3 times; check the log for `NoQuarantineFolder` or `ProcessingFailed`. |
| Messages from my own mail server fail SPF/DMARC or results are ignored | Enter your server's authserv-id under **Settings → Rules → Trusted mail servers**. Results from other servers are ignored by design. |
| A message was quarantined wrongly | **Quarantine → Not spam (restore + learn)**, or select it in the junk folder and click **Not Spam**. Add the sender with **Trust Sender** to bypass quarantine permanently. |
| Lots of spam is missed | Train the Junk folder (**Train from Folder → Spam**) and use **Mark as Spam**; the learning component reaches full weight after 10 examples of each kind (configurable). Lower the spam threshold carefully. |
| New messages are classified late | After bulk synchronisation Outlook skips "new item" events; the periodic scan (default every 5 minutes, configurable) and the end of each Send/Receive catch up. **Scan Inbox** forces a scan. |
| Outlook works offline | Messages are classified from the local copy; moves are queued by Outlook and synchronised when it reconnects; a scan runs after reconnecting. |
| Start-up of Outlook seems slower | The add-in defers its first scan by 20 seconds; check Outlook's *File → Info → Slow and disabled add-ins* for the measured load time. |

## Collecting support information

1. Settings → Diagnostics: set level to **Debug**, reproduce, set back to **Error**.
2. Zip `%LOCALAPPDATA%\SpamFilter\logs` (contains no message content).
3. Optional: **Settings → Diagnostics → Back up database** (contains sender/subject of quarantined messages; share only
   internally).
