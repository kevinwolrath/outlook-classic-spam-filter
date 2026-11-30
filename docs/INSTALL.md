# Installing, configuring, upgrading and removing

## Requirements

* Windows 10 or 11.
* Classic Outlook: Outlook 2016, 2019, 2021, 2024 or Microsoft 365 Apps, **32-bit or 64-bit**, Click-to-Run or MSI.
  (The *new* Outlook for Windows does not run COM/VSTO add-ins.)
* .NET Framework 4.8 (included in current Windows 10/11).
* Visual Studio 2010 Tools for Office runtime — normally installed together with Office. If the installer reports it
  missing, install it from <https://aka.ms/VSTORuntimeDownload>.
* At least one IMAP account configured in Outlook. No additional credentials are needed.

No administrator rights are required: the add-in installs for the current Windows user.

## Install

1. Close Outlook (otherwise the installer asks to close it).
2. Run `SpamFilterForOutlook-<version>.msi` and click **Install**.
   Silent: `msiexec /i SpamFilterForOutlook-<version>.msi /qn`
3. Start Outlook. The **Home** tab shows a **Spam Filter** group.

The installer:
* copies the add-in to `%LOCALAPPDATA%\Programs\Spam Filter for Outlook`;
* registers it under `HKCU\Software\Microsoft\Office\Outlook\Addins\SpamFilter.Outlook` (used by both 32-bit and
  64-bit Outlook);
* adds a VSTO inclusion-list entry so Outlook trusts this signed add-in without a prompt;
* records the detected Outlook platform under `HKCU\Software\SpamFilterForOutlook`.

## First configuration (5 minutes)

1. **Spam Filter → Settings → General.** Leave *Audit-only mode* on for the first days. The filter classifies new mail
   and records decisions in **Statistics**, but moves nothing.
2. **Accounts.** Every IMAP account is listed with its server-side junk folder. Choose another quarantine folder in the
   same account if you prefer (for example a `Spam Review` folder).
3. **Rules → Trusted mail servers.** Enter the authserv-id of your mail server (the first word after
   `Authentication-Results:` in a received message's headers, e.g. `mx.example.com`) so SPF/DKIM/DMARC results are used.
4. **Train from Folder.** Train your Junk folder as *Spam* and a well-kept folder (or Inbox) as *Legitimate*. Messages
   that look suspicious are skipped when training as legitimate.
5. When the statistics look right, clear **Audit-only mode**. Spam is now moved into each account's quarantine folder.

Day to day: select messages and use **Mark as Spam** / **Not Spam** (also in the right-click menu), **Block Sender** /
**Trust Sender**, and **Quarantine** to review, restore or confirm quarantined messages. **Scan Inbox** checks every
recent message that has not been classified yet.

## Upgrade

Run the newer MSI. It replaces the previous version (MSI major upgrade). Settings, training data, quarantine index and
statistics in `%LOCALAPPDATA%\SpamFilter` are kept; the database schema is migrated automatically on the next Outlook
start.

## Uninstall

*Settings → Apps → Installed apps → Spam Filter for Outlook → Uninstall*, or
`msiexec /x SpamFilterForOutlook-<version>.msi /qn`. This removes the program files, the add-in registration and the
inclusion-list entry. Mail is never touched; quarantined messages stay in the junk/quarantine folders. Your data folder
`%LOCALAPPDATA%\SpamFilter` is kept so a reinstall continues where you left off; delete it manually to remove all
training data and settings.

## Deploying to several workstations

The MSI is per-user. Deploy it with your software distribution tool in the user context (for example Intune
"User" install behaviour or a logon script running `msiexec /i ... /qn`). Training data can be shared by exporting it
(**Settings → Training → Export**) and importing it on other workstations.
