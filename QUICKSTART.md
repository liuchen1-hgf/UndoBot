# UndoBot for Windows

Review file edits made by a local AI assistant. UndoBot snapshots a folder, creates a separate workspace containing the files you pick, then compares the baseline, current originals and edited copies. No account, model API or background service. The interface is in Simplified Chinese.

1. Extract the portable ZIP to a writable folder on a local NTFS drive. Alternatively, build from source using PowerShell and `./build.ps1`, then run `bin/UndoBot.exe`. Windows 11 x64 with .NET Framework 4.8 and winsqlite3.dll is the primary target.
2. Drop the included `example` folder onto the home page. Select just the two markdown files in 商品. Click 留底并创建副本.
3. Open the working copy using 复制副本路径. Change one document there with your editor or AI assistant. Stop writing and click 检查改动.
4. Check the changed document. Preview with 预览清单. The default 仅勾选项 exports that one file to a fresh folder. 完整合并 includes the other four original files, including internal pricing notes.

The local vault holds a full unencrypted snapshot. A copy cannot restrict an agent's permissions. Limit access yourself, keep independent backups and review the files before sharing. CSV and Excel warnings are structural checks only. This preview is unsigned.

[Detailed instructions in Chinese](README.md)
