Less Retarded Powershell - install and update

FIRST INSTALL
1. Unzip this file somewhere, like your Downloads folder.
2. Double-click install.bat.
3. Windows may show a blue SmartScreen warning because the app
   is not code-signed. Click "More info", then "Run anyway".
   That warning is about the missing signature, not a virus
   finding. The download checksum is published with every
   release so the file can be verified.
4. The app installs to your own Programs folder, puts a
   shortcut on your Desktop, and starts. No admin password,
   no git, no compiler, nothing else to install. The .NET
   runtime is bundled inside the exe.

UPDATING LATER
Open the app and click the U button in the tab strip.
It checks for the newest version, downloads it, verifies the
checksum, swaps it in, and restarts with your tabs, notes,
history, and settings kept. If anything goes wrong, the old
version is kept and restarted instead, and the app tells you
in plain English what happened.

Your tabs and notes live in
%LOCALAPPDATA%\LessRetardedPowershell and are never touched
by an update.
