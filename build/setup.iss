; Inno Setup 6 – Installer für TRX-Manager (bis 0.0.10 „FT-991A Manager“; gleiche AppId, die alte Installation wird abgelöst)
; Bauen: powershell -File build\release.ps1   (übergibt /DAppVersion=x.y.z)

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#define AppName      "TRX-Manager"
#define AppExe       "TRX-Manager.exe"
#define AppPublisher "DG1MLK"
#define AppUrl       "https://github.com/dg1mlk/TRX-Manager"

[Setup]
AppId={{6F3D2A6E-8B1C-4F6E-9A57-2E1C0D991A01}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoCompany={#AppPublisher}
VersionInfoDescription={#AppName} Setup
DefaultDirName={autopf}\{#AppName}
; nicht in den alten Ordner „FT-991A Manager“ installieren; die alte Installation entfernt PrepareToInstall
UsePreviousAppDir=no
UsePreviousGroup=no
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; Installation ohne Administratorrechte möglich (Benutzer kann im Dialog wählen)
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
LicenseFile=..\LICENSE
SetupIconFile=..\assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
OutputDir=..\dist
OutputBaseFilename=TRX-Manager-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
WizardSizePercent=110
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
CloseApplications=yes
RestartApplications=yes
ShowLanguageDialog=auto

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"

[CustomMessages]
de.NetMissing=TRX-Manager benötigt die „.NET 10 Desktop Runtime“ (x64) von Microsoft, kostenlos.%n%nDownload-Seite jetzt öffnen? Dort „.NET Desktop Runtime 10 – Windows x64“ installieren und danach dieses Setup erneut starten.
en.NetMissing=TRX-Manager requires the free Microsoft ".NET 10 Desktop Runtime" (x64).%n%nOpen the download page now? Install ".NET Desktop Runtime 10 – Windows x64" there and then run this setup again.
de.LaunchApp=TRX-Manager jetzt starten
en.LaunchApp=Launch TRX-Manager now
fr.NetMissing=TRX-Manager nécessite le « .NET 10 Desktop Runtime » (x64) gratuit de Microsoft.%n%nOuvrir la page de téléchargement maintenant ? Installez « .NET Desktop Runtime 10 – Windows x64 », puis relancez cette installation.
fr.LaunchApp=Lancer TRX-Manager maintenant
es.NetMissing=TRX-Manager necesita el «.NET 10 Desktop Runtime» (x64) gratuito de Microsoft.%n%n¿Abrir ahora la página de descarga? Instale «.NET Desktop Runtime 10 – Windows x64» y vuelva a ejecutar este instalador.
es.LaunchApp=Iniciar TRX-Manager ahora
it.NetMissing=TRX-Manager richiede il «.NET 10 Desktop Runtime» (x64) gratuito di Microsoft.%n%nAprire ora la pagina di download? Installare «.NET Desktop Runtime 10 – Windows x64» e poi rieseguire questa installazione.
it.LaunchApp=Avvia TRX-Manager ora

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\bin\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}";  Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent
; Nach einem Update (stille Installation) Programm wieder starten
Filename: "{app}\{#AppExe}"; Flags: nowait; Check: WizardSilent

[Code]
const
  RuntimeUrl = 'https://dotnet.microsoft.com/download/dotnet/10.0';

{ .NET 10 Desktop Runtime (x64) installiert? }
function HasDesktopRuntime10(): Boolean;
var
  FindRec: TFindRec;
begin
  Result := False;
  if FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), FindRec) then
  begin
    try
      repeat
        if FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0 then Result := True;
      until Result or not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

function InitializeSetup(): Boolean;
var
  ErrorCode: Integer;
begin
  Result := True;
  if not HasDesktopRuntime10() then
  begin
    if MsgBox(CustomMessage('NetMissing'), mbConfirmation, MB_YESNO) = IDYES then
      ShellExec('open', RuntimeUrl, '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
    Result := False;
  end;
end;

{ Alte Installation (bis 0.0.10 „FT-991A Manager“, gleiche AppId) in einem anderen Ordner: still deinstallieren.
  Einstellungen und Sicherungen bleiben (der Deinstaller löscht keine Benutzerdaten); das Programm übernimmt sie beim Start. }
function PreviousValue(const Name: String; var Value: String): Boolean;
var
  Key: String;
begin
  Key := ExpandConstant('Software\Microsoft\Windows\CurrentVersion\Uninstall\{#emit SetupSetting("AppId")}_is1');
  Result := RegQueryStringValue(HKCU, Key, Name, Value) or RegQueryStringValue(HKLM, Key, Name, Value);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  OldDir, Uninst: String;
  Code: Integer;
begin
  Result := '';
  if PreviousValue('Inno Setup: App Path', OldDir) and
     (CompareText(RemoveBackslashUnlessRoot(OldDir), RemoveBackslashUnlessRoot(ExpandConstant('{app}'))) <> 0) and
     PreviousValue('UninstallString', Uninst) then
    Exec(RemoveQuotes(Uninst), '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

{ Sprache der Installation als Programmsprache übernehmen, falls noch keine gewählt ist }
procedure CurStepChanged(CurStep: TSetupStep);
var
  LangFile: String;
begin
  if CurStep = ssPostInstall then
  begin
    LangFile := ExpandConstant('{userappdata}\TRX-Manager\language.txt');
    if not FileExists(LangFile) then
    begin
      ForceDirectories(ExtractFileDir(LangFile));
      SaveStringToFile(LangFile, ActiveLanguage(), False);
    end;
  end;
end;
