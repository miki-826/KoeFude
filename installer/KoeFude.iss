#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
[Setup]
#ifdef TestBuild
; 使用中の声筆に触れずに、入れる・消すを確かめるための版
AppId=KoeFudeTest
#else
AppId={{6F0B8E4C-6C0B-4C2A-9B0E-2D3A7F51C826}
AppMutex=KoeFude.SingleInstance
#endif
AppName=声筆
AppVersion={#AppVersion}
AppVerName=声筆 {#AppVersion}
AppPublisher=miki-826
AppPublisherURL=https://github.com/miki-826/KoeFude
VersionInfoVersion={#AppVersion}
VersionInfoDescription=声筆 セットアップ
; 管理者の許可がいらない、利用者ごとの場所に入れる
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\KoeFude
DisableProgramGroupPage=yes
DisableDirPage=auto
DisableWelcomePage=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
SetupIconFile=..\src\KoeFude.App\Assets\KoeFude.ico
UninstallDisplayIcon={app}\KoeFude.exe
UninstallDisplayName=声筆
WizardStyle=modern dynamic
Compression=lzma2/max
SolidCompression=yes
OutputDir=..\dist
OutputBaseFilename=KoeFude-Setup-{#AppVersion}

[Languages]
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"

[Tasks]
Name: "autostart"; Description: "パソコンの起動時に自動で始める"
Name: "desktopicon"; Description: "デスクトップにアイコンを置く"; Flags: unchecked

[InstallDelete]
; 前の版の部品を残さない
Type: filesandordirs; Name: "{app}\tools"

[Files]
Source: "..\dist\KoeFude\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\声筆"; Filename: "{app}\KoeFude.exe"; Comment: "話すと文章になる音声入力"
Name: "{autodesktop}\声筆"; Filename: "{app}\KoeFude.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "KoeFude"; ValueData: """{app}\KoeFude.exe"" --background"; Tasks: autostart

[Run]
Filename: "{app}\KoeFude.exe"; Description: "声筆を始める"; Flags: nowait postinstall skipifsilent

[Code]
procedure CurUninstallStepChanged(Step: TUninstallStep);
var Data: String;
begin
  if Step <> usPostUninstall then exit;
  { アプリの設定画面から登録した場合もあるので、ここで必ず消す }
  RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'KoeFude');
  Data := ExpandConstant('{localappdata}\KoeFude\models');
  if DirExists(Data) and not UninstallSilent then
    if MsgBox('AIのデータ（約1.9GB）も削除しますか？' + #13#10 + '残しておくと、入れ直したときにすぐ使えます。', mbConfirmation, MB_YESNO) = IDYES then
    begin
      DelTree(Data, True, True, True);
      RemoveDir(ExpandConstant('{localappdata}\KoeFude'));
    end;
end;
