[Setup]
AppName=PageSmith OCR
AppVersion=1.0.0
AppPublisher=Your Name
DefaultDirName={autopf}\PageSmith OCR
DefaultGroupName=PageSmith OCR
UninstallDisplayIcon={app}\PageSmithOCR.exe
SetupIconFile=Assets\PageSmithOCR-v2.ico
Compression=lzma2
SolidCompression=yes
OutputDir=installer
OutputBaseFilename=PageSmithOCR-Setup-win-x64

[Files]
Source: "publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\PageSmith OCR"; Filename: "{app}\PageSmithOCR.exe"
Name: "{autodesktop}\PageSmith OCR"; Filename: "{app}\PageSmithOCR.exe"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Additional icons:"

[Run]
Filename: "{app}\PageSmithOCR.exe"; Description: "Launch PageSmith OCR"; Flags: nowait postinstall skipifsilent
