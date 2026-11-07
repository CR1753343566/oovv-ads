; oovv-ads-control 安装包脚本 (Inno Setup 6/7)
;
; 使用前提：先在 oovv-ads-control/ 目录下执行
;   dotnet publish -c Release -p:PublishProfile=FolderProfile
; 该命令会按 Properties/PublishProfiles/FolderProfile.pubxml 把自包含发布产物
; 输出到下面 MyPublishDir 指定的目录，然后再用 Inno Setup 编译本脚本。
;
; 首次使用请在下方手动生成一个新的 GUID 替换 AppId
; (Inno Setup IDE 菜单: Tools -> Generate GUID)，之后版本升级不要再改这个值，
; 否则安装程序会被当成一个"新软件"，无法正确覆盖升级/识别旧版本。

#define MyAppName "ads-control"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "OOVV"
#define MyAppExeName "oovv-ads-control.exe"
#define MyPublishDir "C:\Users\Public\Documents\roll-ads"

[Setup]
AppId=7AA93926-2D4C-42C3-8CB9-C098A1F5BFE8
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=Output
OutputBaseFilename={#MyAppName}_Setup_{#MyAppVersion}
Compression=lzma
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\{#MyAppExeName}
PrivilegesRequired=admin

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加图标:"
Name: "autostart"; Description: "开机自动启动（适用于触摸屏一体机）"; GroupDescription: "附加选项:"; Flags: unchecked

[Files]
Source: "{#MyPublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\卸载 {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon
Name: "{userstartup}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: autostart

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "安装完成后立即运行"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}"
