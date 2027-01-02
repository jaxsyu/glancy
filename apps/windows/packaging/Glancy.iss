#ifndef Payload
  #error Specify a verified Payload with Build-Installer.ps1
#endif
#ifndef Candidate
  #error A source commit is required
#endif
#ifndef ProductVersion
  #error Missing product version
#endif

[Setup]
AppId=Glancy.Reader
AppName=Glancy
AppVersion={#ProductVersion} ({#Copy(Candidate, 1, 12)})
AppPublisher=Glancy
VersionInfoVersion={#ProductVersion}.0
VersionInfoDescription=Glancy
SetupIconFile=..\src\Glancy\Assets\Glancy.ico
UninstallDisplayIcon={app}\Glancy.exe
DefaultDirName={localappdata}\Programs\Glancy
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableWelcomePage=yes
ShowLanguageDialog=auto
LanguageDetectionMethod=uilanguage
AllowUNCPath=no
AllowNetworkDrive=no
PrivilegesRequired=lowest
SetupArchitecture=x64
ArchitecturesAllowed=x64os
MinVersion=10.0
Compression=lzma2/max
SolidCompression=yes
UsePreviousTasks=yes
WizardStyle=modern dynamic
ChangesAssociations=yes
CloseApplications=no
RestartApplications=no
OutputBaseFilename=Glancy-{#ProductVersion}-win-x64-{#Copy(Candidate, 1, 12)}
OutputDir=..\artifacts\installer

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "zh"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[CustomMessages]
en.Preview=Preview Markdown in Explorer where available. Online images may load (turn off in Settings > Privacy).
zh.Preview=在资源管理器预览 Markdown（保留已有处理器，可能联网加载图片，可在设置 → 隐私关闭）
en.PreviewGroup=Optional integration
zh.PreviewGroup=可选功能
en.PreviewSkipped=Some file types already have a preview handler or could not be registered. Existing handlers were preserved. You can still open these files in Glancy.
zh.PreviewSkipped=部分文件类型已有预览程序或无法登记。已保留原设置，你仍可在 Glancy 中打开这些文件。
en.IntegrationFailed=Windows could not register all Glancy file types. You can still open files from Glancy.
zh.IntegrationFailed=Windows 未能登记所有文件类型。仍可从 Glancy 中打开文件。
en.CloseReader=Close Glancy and the File Explorer preview pane, then retry. Windows may take a few minutes to release the preview handler.
zh.CloseReader=请关闭 Glancy 和资源管理器的预览窗格后重试。Windows 可能需要几分钟才能释放预览组件。
en.OldLocation=Uninstall the previous Glancy installation before choosing a different location.
zh.OldLocation=如需更改安装位置，请先卸载之前安装的 Glancy。
en.Occupied=The installation folder or Start menu shortcut is already in use. Choose an empty folder and check the existing shortcut before retrying.
zh.Occupied=安装目录或开始菜单快捷方式已被占用。请检查已有快捷方式，使用空目录重试。
en.UnregisterFailed=Windows could not remove all Glancy file registrations. Reinstall at the same location and retry the uninstall.
zh.UnregisterFailed=Windows 未能移除全部 Glancy 文件登记。可安装到原目录后重新卸载。

[Tasks]
Name: "preview"; Description: "{cm:Preview}"; GroupDescription: "{cm:PreviewGroup}"; Flags: unchecked

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{userprograms}\Glancy"; Filename: "{app}\Glancy.exe"; WorkingDir: "{app}"; AppUserModelID: "Glancy.Reader"

[Code]
#include "ShellRegistration.iss"
