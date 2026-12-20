; Open-TRCC Inno Setup Script
; Suíte de Controle e Customização de LCD para Watercoolers Thermalright
#define MyAppName "Open-TRCC"
#define MyAppVersion "1.1.0"
#define MyAppPublisher "Open-TRCC contributors"
#define MyAppURL "https://github.com/ropcastr/Open-TRCC"
#define MyAppExeName "Open-TRCC.exe"

[Setup]
AppId={{9F82C10E-6F3C-4E7B-8A4D-3D19EF4A7B82}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} v{#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={autopf}\{#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesInstallIn64BitMode=x64os
OutputDir=installer_output
OutputBaseFilename=Open-TRCC-Setup-v{#MyAppVersion}
SetupIconFile=src\WatercoolerLcd.App\Assets\app_icon.ico
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
CloseApplicationsFilter=Open-TRCC.exe,OpenTRCC.exe,USBLCD.exe,ffmpeg.exe

[Languages]
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "startupicon"; Description: "{cm:StartupTaskDesc}"; GroupDescription: "{cm:StartupGroupDesc}"; Flags: unchecked

[Files]
Source: "publish\installer-payload\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; NOTA: Não utilize 'Flags: ignoreversion' em arquivos de sistema compartilhados

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\app_icon.ico"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\app_icon.ico"; Tasks: desktopicon

[Run]
Filename: "{sys}\schtasks.exe"; Parameters: "/Create /TN ""{#MyAppName}"" /TR ""\""{app}\{#MyAppExeName}\"" --minimized"" /SC ONLOGON /RL HIGHEST /F"; Flags: runhidden; Tasks: startupicon
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall shellexec skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /T /IM {#MyAppExeName}"; Flags: runhidden; RunOnceId: "StopOpenTRCC"
Filename: "{sys}\taskkill.exe"; Parameters: "/F /T /IM OpenTRCC.exe"; Flags: runhidden; RunOnceId: "StopLegacyOpenTRCC"
Filename: "{sys}\taskkill.exe"; Parameters: "/F /T /IM USBLCD.exe"; Flags: runhidden; RunOnceId: "StopUsbLcdHelper"
Filename: "{sys}\taskkill.exe"; Parameters: "/F /T /IM ffmpeg.exe"; Flags: runhidden; RunOnceId: "StopFfmpegHelper"

[CustomMessages]
brazilianportuguese.StartupTaskDesc=Iniciar Open-TRCC automaticamente com o Windows
brazilianportuguese.StartupGroupDesc=Opcoes de Inicializacao:
brazilianportuguese.RemoveUserDataPrompt=O Open-TRCC foi removido. Deseja apagar tambem os temas, preferencias e logs deste usuario? Se escolher Nao, os arquivos serao mantidos para uma futura reinstalacao.
brazilianportuguese.RemoveUserDataFailed=Nao foi possivel remover todos os dados. Verifique as pastas %LOCALAPPDATA%\Open-TRCC e %LOCALAPPDATA%\OpenTRCC.
english.StartupTaskDesc=Start Open-TRCC automatically with Windows
english.StartupGroupDesc=Startup Options:
english.RemoveUserDataPrompt=Open-TRCC was removed. Do you also want to delete this user's themes, preferences, and logs? Choose No to keep them for a future reinstall.
english.RemoveUserDataFailed=Some user data could not be removed. Check %LOCALAPPDATA%\Open-TRCC and %LOCALAPPDATA%\OpenTRCC.

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  UserDataDir: String;
  LegacyUserDataDir: String;
  RemovedAllData: Boolean;
  ResultCode: Integer;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    Exec(ExpandConstant('{sys}\schtasks.exe'), '/Delete /TN "Open-TRCC" /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Open-TRCC');
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'OpenTRCC');
    LegacyUserDataDir := ExpandConstant('{localappdata}\OpenTRCC');
    UserDataDir := ExpandConstant('{localappdata}\Open-TRCC');
    if (DirExists(UserDataDir) or DirExists(LegacyUserDataDir)) and
       (MsgBox(ExpandConstant('{cm:RemoveUserDataPrompt}'), mbConfirmation,
          MB_YESNO or MB_DEFBUTTON2) = IDYES) then
    begin
      RemovedAllData := True;
      if DirExists(UserDataDir) then
        RemovedAllData := DelTree(UserDataDir, True, True, True) and RemovedAllData;
      if DirExists(LegacyUserDataDir) then
        RemovedAllData := DelTree(LegacyUserDataDir, True, True, True) and RemovedAllData;
      if not RemovedAllData then
        MsgBox(ExpandConstant('{cm:RemoveUserDataFailed}'), mbError, MB_OK);
    end;
  end;
end;

