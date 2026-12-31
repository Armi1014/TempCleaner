[Setup]
AppId=Armi1014.TempCleaner
AppName=TempCleaner
AppVersion={#ProductVersion}
AppPublisher=TempCleaner contributors
AppPublisherURL=https://github.com/Armi1014/TempCleaner
AppUpdatesURL=https://github.com/Armi1014/TempCleaner/releases/latest
DefaultDirName={localappdata}\Programs\TempCleaner
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile=..\src\TempCleaner.App\TempCleaner.ico
UninstallDisplayIcon={app}\TempCleaner.exe
OutputBaseFilename=TempCleaner-{#ProductVersion}-Setup-x64
VersionInfoVersion={#ProductVersion}.0
WizardStyle=modern
DisableWelcomePage=yes
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=no
DisableFinishedPage=yes
ShowLanguageDialog=no
UsePreviousLanguage=no
Compression=lzma2/fast
SolidCompression=yes
RestartApplications=no
CloseApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "hu"; MessagesFile: "compiler:Languages\Hungarian.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Files]
Source: "{#PackageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\TempCleaner"; Filename: "{app}\TempCleaner.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\TempCleaner.exe"; WorkingDir: "{app}"; Flags: nowait skipifsilent
