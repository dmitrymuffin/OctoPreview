; OctoPreview's installer: a folder to choose, a progress bar, a desktop
; shortcut and "start with Windows" to tick (owner 28.12).
;
; Compiled by build.ps1 -Installer with Inno Setup 6:
;
;   ISCC /DVersion=1.0.3-beta /DNumeric=1.0.3.180 /DSource=<folder> /DOut=<folder> installer\OctoPreview.iss
;
; Source is the program laid out the way Velopack lays it (Update.exe, the
; ".portable" mark, current\OctoPreview.exe): updates from inside the program
; stay Velopack's, this file only puts the first copy in place and takes the
; last one away. The ".portable" mark tells Velopack that the line in Windows'
; installed apps and the shortcuts are not its own, so an update leaves them.
;
; The first three releases were installed by Velopack's own setup, into
; %LocalAppData%\OctoPreview with a line of its own in installed apps. This
; installer takes such a copy over: same folder by default, the old line off.

#ifndef Version
  #error The version is not given: /DVersion=1.0.3-beta
#endif
#ifndef Numeric
  #error The exe's four numbers are not given: /DNumeric=1.0.3.180
#endif
#ifndef Source
  #error The folder with the laid-out program is not given: /DSource=...
#endif
#ifndef Out
  #define Out "."
#endif

#define Repo "https://github.com/dmitrymuffin/OctoPreview"

[Setup]
AppId=OctoPreview
AppName=OctoPreview
AppVersion={#Version}
AppPublisher=OctoPreview
AppPublisherURL={#Repo}
AppSupportURL={#Repo}
UninstallDisplayName=OctoPreview
UninstallDisplayIcon={app}\current\OctoPreview.exe
VersionInfoVersion={#Numeric}
VersionInfoProductName=OctoPreview
VersionInfoProductTextVersion={#Version}
VersionInfoDescription=OctoPreview Setup
; For this user only and with no administrator's rights: the program updates
; itself, so its folder must stay writable to the one who runs it.
PrivilegesRequired=lowest
DefaultDirName={autopf}\OctoPreview
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; The pages: folder, the two ticks, progress, done.
DisableWelcomePage=yes
DisableDirPage=no
DisableProgramGroupPage=yes
DisableReadyPage=yes
DirExistsWarning=no
; Russian on a Russian Windows, English on any other (the program's own rule).
ShowLanguageDialog=no
LanguageDetectionMethod=uilanguage
; A copy running from the chosen folder is closed by Windows' Restart Manager;
; the program saves and leaves on that request.
CloseApplications=yes
RestartApplications=no
WizardStyle=modern
WizardImageFile=art\side-164.bmp,art\side-246.bmp,art\side-328.bmp
WizardSmallImageFile=art\corner-55.bmp,art\corner-83.bmp,art\corner-110.bmp,art\corner-138.bmp,art\corner-165.bmp
SetupIconFile=..\src\OctoPreview\Assets\octopreview.ico
OutputDir={#Out}
OutputBaseFilename=OctoPreview-win-Setup
Compression=lzma2/max
SolidCompression=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

; The pages say less than Inno Setup's own wording does (owner 28.12: short
; and clear), and nothing carries a long dash.
[Messages]
en.WizardSelectDir=Install folder
ru.WizardSelectDir=Папка установки
en.SelectDirDesc=Where should OctoPreview be installed?
ru.SelectDirDesc=Куда установить OctoPreview?
en.SelectDirLabel3=OctoPreview will be installed into this folder.
ru.SelectDirLabel3=OctoPreview будет установлен в эту папку.
en.SelectDirBrowseLabel=To choose another one, click Browse.
ru.SelectDirBrowseLabel=Чтобы выбрать другую, нажмите «Обзор».
en.WizardSelectTasks=Shortcut and autostart
ru.WizardSelectTasks=Ярлык и автозапуск
en.SelectTasksDesc=What should Setup do as well?
ru.SelectTasksDesc=Что ещё сделать при установке?
en.SelectTasksLabel2=Tick what you need and click Install.
ru.SelectTasksLabel2=Отметьте нужное и нажмите «Установить».
en.FinishedHeadingLabel=OctoPreview is installed
ru.FinishedHeadingLabel=OctoPreview установлен
en.FinishedLabelNoIcons=The program is ready.
ru.FinishedLabelNoIcons=Программа готова к работе.
en.FinishedLabel=The program is ready.
ru.FinishedLabel=Программа готова к работе.
en.ClickFinish=Click Finish to close Setup.
ru.ClickFinish=Нажмите «Завершить», чтобы закрыть установку.
ru.SetupWindowTitle=Установка %1
ru.UninstallAppFullTitle=Удаление %1
; The uninstall's own two boxes, in the program's words (UninstallAsk).
en.UninstallAppTitle=OctoPreview Uninstall
ru.UninstallAppTitle=Удаление OctoPreview
en.ConfirmUninstall=Remove %1 from this computer?
ru.ConfirmUninstall=Удалить %1 с этого компьютера?
en.UninstalledAll=%1 has been removed.
ru.UninstalledAll=%1 удалён.

[CustomMessages]
en.DesktopShortcut=Create a desktop shortcut
ru.DesktopShortcut=Создать ярлык на рабочем столе
en.Autostart=Start with Windows
ru.Autostart=Запускать вместе с Windows
en.FolderNotWritable=Setup cannot write to this folder. Choose another one.
ru.FolderNotWritable=В эту папку нельзя записывать. Выберите другую.
en.CloseIt=OctoPreview is running. Close it (tray icon, Exit) and press Retry.
ru.CloseIt=OctoPreview запущен. Закройте его (значок в трее, «Выход») и нажмите «Повтор».
en.RuntimeCaption=.NET 8
ru.RuntimeCaption=.NET 8
en.RuntimeText=OctoPreview needs the .NET 8 Desktop Runtime. It is downloaded from Microsoft and installed.
ru.RuntimeText=Для OctoPreview нужен .NET 8 Desktop Runtime. Он скачивается с сайта Microsoft и устанавливается.
en.RuntimeInstalling=Installing .NET 8
ru.RuntimeInstalling=Устанавливается .NET 8
en.RuntimeFailed=The .NET 8 Desktop Runtime could not be installed. Install it from dotnet.microsoft.com and run this setup again.
ru.RuntimeFailed=Не удалось установить .NET 8 Desktop Runtime. Установите его с dotnet.microsoft.com и запустите установку ещё раз.
; The program's own question (UninstallSettingsAsk), word for word.
en.SettingsToo=Remove the settings as well: profiles, groups and preview positions?%n%nIf you answer "No", they stay on this computer and a new install picks them up.
ru.SettingsToo=Удалить и настройки: профили, группы и расположение превью?%n%nЕсли ответить «Нет», они останутся на этом компьютере, и новая установка их подхватит.

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopShortcut}"
Name: "autostart"; Description: "{cm:Autostart}"; Flags: unchecked

[Files]
Source: "{#Source}\Update.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Source}\OctoPreview.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Source}\.portable"; DestDir: "{app}"; Flags: ignoreversion
; An installer kept from an older release must not put an older program over
; one that has updated itself since: older programs drop settings they do not know.
Source: "{#Source}\current\*"; DestDir: "{app}\current"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: NotOlderThanInstalled

[Icons]
; As Velopack made them: the program in "current", and the id that ties the
; shortcut to the running window on the taskbar.
Name: "{userprograms}\OctoPreview"; Filename: "{app}\current\OctoPreview.exe"; WorkingDir: "{app}\current"; AppUserModelID: "velopack.OctoPreview"
Name: "{userdesktop}\OctoPreview"; Filename: "{app}\current\OctoPreview.exe"; WorkingDir: "{app}\current"; AppUserModelID: "velopack.OctoPreview"; Tasks: desktopicon

[Registry]
; The same line the program's own "Start with Windows" writes (Autostart.cs),
; and Windows' "disabled in Task Manager" mark off it.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "OctoPreview"; ValueData: """{app}\current\OctoPreview.exe"""; Flags: uninsdeletevalue; Tasks: autostart
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"; ValueType: none; ValueName: "OctoPreview"; Flags: deletevalue dontcreatekey; Tasks: autostart

[Run]
Filename: "{app}\current\OctoPreview.exe"; Description: "{cm:LaunchProgram,OctoPreview}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; What updates put there after the installer. Never the whole folder: the
; player may have chosen one with other things in it.
Type: filesandordirs; Name: "{app}\current"
Type: filesandordirs; Name: "{app}\packages"
Type: files; Name: "{app}\uninstall-answer"
Type: dirifempty; Name: "{app}"

[Code]
const
  FirstSetupKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\OctoPreview';
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RuntimeUrl = 'https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe';
  RuntimeFile = 'windowsdesktop-runtime-win-x64.exe';

var
  RuntimePage: TDownloadWizardPage;
  TasksSeen: Boolean;

function SameFolder(const A, B: String): Boolean;
begin
  Result := CompareText(RemoveBackslashUnlessRoot(A), RemoveBackslashUnlessRoot(B)) = 0;
end;

{ Where Velopack's own setup put a copy (the first three releases), or nothing. }
function FirstSetupFolder: String;
begin
  Result := '';
  if not RegQueryStringValue(HKEY_CURRENT_USER, FirstSetupKey, 'InstallLocation', Result) then
    Result := '';
  Result := RemoveBackslashUnlessRoot(Trim(Result));
  if (Result <> '') and not FileExists(Result + '\Update.exe') then
    Result := '';
end;

procedure InitializeWizard;
var
  Old: String;
begin
  RuntimePage := CreateDownloadPage(CustomMessage('RuntimeCaption'), CustomMessage('RuntimeText'), nil);

  { A copy from the first setup is taken over where it stands, unless the player picks another folder. }
  Old := FirstSetupFolder;
  if (Old <> '') and (WizardForm.PrevAppDir = '') then
    WizardForm.DirEdit.Text := Old;
end;

{ The tick shows what is true now: the program has the same switch in its settings. }
procedure CurPageChanged(CurPageID: Integer);
var
  Line: String;
begin
  { The page with the ticks is the last one before the files go in, so its button says so. }
  if CurPageID = wpSelectTasks then
    WizardForm.NextButton.Caption := SetupMessage(msgButtonInstall);

  if (CurPageID = wpSelectTasks) and not TasksSeen then
  begin
    TasksSeen := True;
    if RegQueryStringValue(HKEY_CURRENT_USER, RunKey, 'OctoPreview', Line) and (Trim(Line) <> '') then
      WizardSelectTasks('autostart');
  end;
end;

{ The program updates itself in its folder, so the folder must take a file from this user. }
function Writable(Dir: String): Boolean;
var
  Probe: String;
begin
  Dir := RemoveBackslashUnlessRoot(Dir);
  while (Dir <> '') and not DirExists(Dir) and (ExtractFileDir(Dir) <> Dir) do
    Dir := ExtractFileDir(Dir);
  Probe := AddBackslash(Dir) + 'octopreview-setup-probe.tmp';
  Result := SaveStringToFile(Probe, '', False);
  if Result then
    DeleteFile(Probe);
end;

{ A copy from the first setup in another folder than the chosen one is removed
  after the install, so it must not be running. Windows refuses to rename a
  folder a running program lives in, and that is the test. (A copy in the chosen
  folder is closed by the Restart Manager, see CloseApplications.) }
function FirstCopyClosed: Boolean;
var
  Old, Current: String;
begin
  Result := True;
  Old := FirstSetupFolder;
  if (Old = '') or SameFolder(Old, WizardDirValue) then
    Exit;
  Current := Old + '\current';
  while DirExists(Current) and not RenameFile(Current, Current + '.leaving') do
  begin
    if SuppressibleMsgBox(CustomMessage('CloseIt'), mbError, MB_RETRYCANCEL, IDCANCEL) <> IDRETRY then
    begin
      Result := False;
      Exit;
    end;
  end;
  if DirExists(Current + '.leaving') then
    RenameFile(Current + '.leaving', Current);
end;

function RuntimeThere: Boolean;
var
  Found: TFindRec;
begin
  Result := False;
  if FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\8.*'), Found) then
  begin
    try
      repeat
        if (Found.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
          Result := True;
      until Result or not FindNext(Found);
    finally
      FindClose(Found);
    end;
  end;
end;

{ The program is built for .NET 8 and does not carry it. When Windows has none,
  Microsoft's own installer is downloaded and run; it asks for administrator's
  rights itself. }
function RuntimeReady: Boolean;
var
  Code: Integer;
begin
  Result := RuntimeThere;
  if Result then
    Exit;

  Log('No .NET 8 Desktop Runtime on this machine: downloading ' + RuntimeUrl);
  RuntimePage.Clear;
  RuntimePage.Add(RuntimeUrl, RuntimeFile, '');
  RuntimePage.Show;
  try
    try
      RuntimePage.Download;
      RuntimePage.SetText(CustomMessage('RuntimeInstalling'), '');
      Code := -1;
      Result := ShellExec('', ExpandConstant('{tmp}\') + RuntimeFile, '/install /quiet /norestart', '', SW_SHOW, ewWaitUntilTerminated, Code);
      if Result then
        Log('The .NET 8 Desktop Runtime installer ended with ' + IntToStr(Code))
      else
        Log('The .NET 8 Desktop Runtime installer did not start: ' + SysErrorMessage(Code));
      Result := Result and RuntimeThere;
      if not Result then
        SuppressibleMsgBox(CustomMessage('RuntimeFailed'), mbError, MB_OK, IDOK);
    except
      Log('The .NET 8 Desktop Runtime step failed: ' + GetExceptionMessage);
      if not RuntimePage.AbortedByUser then
        SuppressibleMsgBox(CustomMessage('RuntimeFailed') + #13#10#13#10 + GetExceptionMessage, mbError, MB_OK, IDOK);
      Result := False;
    end;
  finally
    RuntimePage.Hide;
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID = wpSelectDir then
  begin
    if not Writable(WizardDirValue) then
    begin
      SuppressibleMsgBox(CustomMessage('FolderNotWritable'), mbError, MB_OK, IDOK);
      Result := False;
    end;
  end
  else if CurPageID = wpSelectTasks then
    Result := FirstCopyClosed and RuntimeReady;
end;

function NotOlderThanInstalled: Boolean;
var
  Theirs, Ours: Int64;
begin
  Result := True;
  if GetPackedVersion(AddBackslash(WizardDirValue) + 'current\OctoPreview.exe', Theirs) and StrToVersion('{#Numeric}', Ours) then
    Result := ComparePackedVersion(Ours, Theirs) >= 0;
end;

{ The first setup's line in installed apps comes off, its copy elsewhere goes,
  and a desktop shortcut nobody ticked does not stay behind from it. }
procedure TakeOverFromFirstSetup;
var
  Old: String;
begin
  Old := FirstSetupFolder;
  RegDeleteKeyIncludingSubkeys(HKEY_CURRENT_USER, FirstSetupKey);
  if Old = '' then
    Exit;
  if not SameFolder(Old, ExpandConstant('{app}')) then
  begin
    DelTree(Old + '\current', True, True, True);
    DelTree(Old + '\packages', True, True, True);
    DeleteFile(Old + '\Update.exe');
    DeleteFile(Old + '\OctoPreview.exe');
    RemoveDir(Old);
  end;
  if not WizardIsTaskSelected('desktopicon') then
    DeleteFile(ExpandConstant('{userdesktop}\OctoPreview.lnk'));
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    TakeOverFromFirstSetup;
    { The tick taken off means off. }
    if not WizardIsTaskSelected('autostart') then
      RegDeleteValue(HKEY_CURRENT_USER, RunKey, 'OctoPreview');
  end;
end;

{ ---- taking the program off ------------------------------------------------ }

{ The answer about the settings, for the program's own part of the uninstall
  (Updates/Uninstall.cs). The program leaves it here when the uninstall was
  started from its settings, where the question was asked already. }
function AnswerFile: String;
begin
  Result := ExpandConstant('{app}\uninstall-answer');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Code, I: Integer;
  Exe: String;
begin
  if CurUninstallStep <> usUninstall then
    Exit;

  { "No" keeps everything, so it is the answer under Enter and the one a silent uninstall gets. }
  if not FileExists(AnswerFile) then
  begin
    if SuppressibleMsgBox(CustomMessage('SettingsToo'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
      SaveStringToFile(AnswerFile, 'all', False)
    else
      SaveStringToFile(AnswerFile, 'keep', False);
  end;

  { The program's part: the copy in the tray asked to close, "Start with
    Windows" off, its own files in the data folder removed. Then the exe is
    waited for: a process that has just ended holds its file a moment longer. }
  Exe := ExpandConstant('{app}\current\OctoPreview.exe');
  if FileExists(Exe) then
  begin
    Exec(Exe, '--veloapp-uninstall {#Version}', '', SW_HIDE, ewWaitUntilTerminated, Code);
    for I := 1 to 50 do
    begin
      if DeleteFile(Exe) or not FileExists(Exe) then
        Break;
      Sleep(100);
    end;
  end;
end;
