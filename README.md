# BimmerDock.Common

Shared code of the [BimmerDock](https://bimmerdock.com) apps for BMW diagnostics and coding:
[ESeries Switch](https://github.com/BimmerDock/ESeriesSwitch), [ESeries Link](https://github.com/BimmerDock/ESeriesLink)
and ESeries Studio. Every app compiles the library into its own single `.exe`, so each one works on its own, with or
without the others installed. A fix is made once, here, and every app gets it with its next release.

| Package | What it does |
|---|---|
| **BimmerDock.Ediabas** | The EDIABAS configuration of the PC: which EDIABAS is active (E-series tools or ISTA+), the interface (ICOM, ENET, K+DCAN, offline) with `LoadWin64`, the ICOM and ENET address, the K+DCAN port, the NFS (WinKFP) interface. `BackupCleanup` keeps the backup folders from growing forever (older than 30 days goes, the newest 5 of every file always stay). |
| BimmerDock.Icom *(planned)* | Finding ICOM / ICOM Next interfaces (SLP), reserving and releasing them (nVM). |
| **BimmerDock.Ista** | Reads the databases of a BMW ISTA that the user has on disk, installed or only unpacked: the encrypted index, databases cut into 2 GB pieces, the rules that say which cars a document, or a part of it, is for (chassis, engine, steering, month of production, equipment), the car behind a chassis number, texts and pictures. ISTA does not have to run and nothing is written into its folder. The package contains no BMW data and no key; its tests use made-up data. |
| **BimmerDock.Shared** | What the apps share on one PC: the folder `C:\ProgramData\BimmerDock` (writable for every signed-in user, whoever creates it) and the ESeries Link's state file `link-state.json` (ICOMs, reservations, car, battery) with atomic writes and a watcher; and the Link's command pipe (`LinkPipeServer` / `LinkPipeClient`): the other apps ask the running Link to reserve or release an ICOM, only the Windows user who runs the Link can connect. Fields and commands are only ever added, so apps of different versions understand each other. |

## Rules the code keeps

- **INI files are changed one value at a time, byte-exact.** Only the value of an existing line changes: spacing,
  comments, accents and line endings stay as they were, and no line is ever added or removed. A missing line is an
  error (`IniKeyMissingException`), never guessed.
- **A backup before every change**, into `IniFile.BackupDirectory` (one per file and second, the original kept).
- **Several apps, one file:** a write holds the file exclusively from reading to writing and waits a little for another
  program that has it open, so two apps never overwrite each other's change.
- **No translated text in the library:** errors are typed exceptions with the details as properties; each app shows
  them in its own language.
- **The files are the contract.** Apps of different versions work side by side because they read and write the same
  files the same way; the library keeps no copy of them.

## Development

The apps reference the NuGet packages. To work on the library and an app together, clone this repository next to the
app's folder (`source\repos\BimmerDock.Common` beside `source\repos\ESeriesSwitch`): the app's build then uses the
project here instead of the package.

```
dotnet test BimmerDock.Common.slnx
```

Release: push a version tag (`v0.1.0`); the CI builds, tests and publishes the packages to nuget.org
(Trusted Publishing, no stored API key).

## License

MIT, see [LICENSE](LICENSE). Not affiliated with or endorsed by BMW AG.
