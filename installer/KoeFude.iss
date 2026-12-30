#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
[Setup]
#ifdef TestBuild
; 使用中の声筆に触れずに、入れる・消すを確かめるための版
AppId=KoeFudeTest
#define Id "KoeFudeTest"
#define UninstallId "KoeFudeTest"
#define Shown "声筆テスト"
#else
#define Id "KoeFude"
#define UninstallId "{6F0B8E4C-6C0B-4C2A-9B0E-2D3A7F51C826}"
#define Shown "声筆"
AppId={{6F0B8E4C-6C0B-4C2A-9B0E-2D3A7F51C826}
AppMutex=KoeFude.SingleInstance
#endif
AppName={#Shown}
AppVersion={#AppVersion}
AppVerName={#Shown} {#AppVersion}
AppPublisher=miki-826
AppPublisherURL=https://github.com/miki-826/KoeFude
VersionInfoVersion={#AppVersion}
VersionInfoDescription=声筆 セットアップ
; 管理者の許可がいらない、利用者ごとの場所に入れる
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\{#Id}
DisableProgramGroupPage=yes
DisableDirPage=auto
DisableWelcomePage=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
SetupIconFile=..\src\KoeFude.App\Assets\KoeFude.ico
UninstallDisplayIcon={app}\KoeFude.exe
UninstallDisplayName={#Shown}
WizardStyle=modern dynamic
Compression=lzma2/max
SolidCompression=yes
OutputDir=..\dist
OutputBaseFilename={#Id}-Setup-{#AppVersion}

[Languages]
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"

[Tasks]
Name: "autostart"; Description: "パソコンの起動時に自動で始める（常駐中はメモリを約2.5GB使います）"; Check: IsFirstInstall
Name: "desktopicon"; Description: "デスクトップにアイコンを置く"; Flags: unchecked

[InstallDelete]
; 前の版の部品を残さない
Type: filesandordirs; Name: "{app}\tools"

[Files]
Source: "..\dist\KoeFude\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\{#Shown}"; Filename: "{app}\KoeFude.exe"; Comment: "話すと文章になる音声入力"
Name: "{autodesktop}\{#Shown}"; Filename: "{app}\KoeFude.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#Id}"; ValueData: """{app}\KoeFude.exe"" --background"; Tasks: autostart
; Windows の設定で切った記録が残っていると、入れ直しても始まらない
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"; ValueType: none; ValueName: "{#Id}"; Flags: deletevalue; Tasks: autostart

[Run]
Filename: "{app}\KoeFude.exe"; Description: "声筆を始める"; Flags: nowait postinstall skipifsilent

[Code]
{ 入れ直すときは自動起動を聞かない。アプリ側で切った設定を勝手に戻さないため }
function IsFirstInstall: Boolean;
begin
  Result := not RegKeyExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#UninstallId}_is1');
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var Data: String;
begin
  if Step <> usPostUninstall then exit;
  { アプリの設定画面から登録した場合もあるので、ここで必ず消す }
  RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', '{#Id}');
  RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run', '{#Id}');
  Data := ExpandConstant('{localappdata}\{#Id}\models');
  if (DirExists(Data) or DirExists(ExpandConstant('{userappdata}\{#Id}'))) and not UninstallSilent then
    if MsgBox('AIのデータ（約1.9GB）と、設定・単語帳も削除しますか？' + #13#10 + '残しておくと、入れ直したときにすぐ使えます。', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    begin
      DelTree(Data, True, True, True);
      RemoveDir(ExpandConstant('{localappdata}\{#Id}'));
      DelTree(ExpandConstant('{userappdata}\{#Id}'), True, True, True);
    end;
end;
