; Spruce (formerly PC Cleaner) installer (Inno Setup 6): per-machine, in Program Files. Build with build\setup.ps1, which passes /DMyAppVersion=<csproj Version>.

#ifndef MyAppVersion
  #error MyAppVersion is not defined. Build with build\setup.ps1 (ISCC /DMyAppVersion=<version>).
#endif

[Setup]
; Inno writes the HKLM uninstall key as "<AppId>_is1" = SelfIdentity.InnoUninstallKeyName. "{{" escapes the brace.
AppId={{6E1B2C47-8D3A-4F59-9A2E-5C7D41B0F3A8}
AppName=Spruce
AppVersion={#MyAppVersion}
AppPublisher=Spruce
; Spec §2.5 F1 / §6.6: only administrators can change the files, so the app may offer "Yönetici olarak yeniden başlat".
; 64-bit install mode below makes {autopf} C:\Program Files, the folder InstallLocation.IsProtected checks.
DefaultDirName={autopf}\Spruce
; Fixed folder: [InstallDelete] wipes {app}\wwwroot and {app}\runtimes, which must only ever be ours.
DisableDirPage=yes
UsePreviousAppDir=no
PrivilegesRequired=admin
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\PcCleaner.App.exe
UninstallDisplayName=Spruce
SetupIconFile=..\src\PcCleaner.App\app.ico
OutputDir=..\artifacts
OutputBaseFilename=Spruce-Setup-{#MyAppVersion}
; The app holds Local\PCCleaner.UI / Local\PCCleaner.Headless; unprefixed names resolve to the same session namespace.
AppMutex=PCCleaner.UI,PCCleaner.Headless
; Windows 10 2004, the version the app is built against (TargetFramework); InstallerScriptTests keeps them in step.
MinVersion=10.0.19041
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[Messages]
WinVersionTooLowError=Spruce için Windows 10 sürüm 2004 ya da daha yenisi gerekir (Windows 11 de olur).
; AppMutex hits: the window may be closed while a scheduled scan still runs in the background, so name both.
SetupAppRunningError=Spruce açık ya da arka planda tarama yapıyor.%n%nDevam etmek için Spruce'u kapat (arka plandaki taramanın bitmesini bekle) ve Tamam'a bas. Vazgeçmek için İptal'e bas.
UninstallAppRunningError=Spruce açık ya da arka planda tarama yapıyor.%n%nDevam etmek için Spruce'u kapat (arka plandaki taramanın bitmesini bekle) ve Tamam'a bas. Vazgeçmek için İptal'e bas.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[InstallDelete]
; Hashed UI bundles and the old runtimes\ folder from earlier builds would otherwise pile up across updates.
Type: filesandordirs; Name: "{app}\wwwroot"
Type: filesandordirs; Name: "{app}\runtimes"
; Renamed from "PC Cleaner": the earlier machine-wide install folder and its shortcuts. All are admin-only places
; ({autopf}, common Start menu, common desktop), so deleting them here is safe (R29 is about user-writable places).
Type: filesandordirs; Name: "{autopf}\PC Cleaner"
Type: files; Name: "{autoprograms}\PC Cleaner.lnk"
Type: files; Name: "{autodesktop}\PC Cleaner.lnk"

[Files]
Source: "..\artifacts\publish\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\Spruce"; Filename: "{app}\PcCleaner.App.exe"; AppUserModelID: "PcCleaner.App"
Name: "{autodesktop}\Spruce"; Filename: "{app}\PcCleaner.App.exe"; AppUserModelID: "PcCleaner.App"; Tasks: desktopicon

[Run]
; Never elevated: the app opens with the user's own rights, as from the Start menu.
Filename: "{app}\PcCleaner.App.exe"; Description: "Spruce'u başlat"; Flags: nowait postinstall skipifsilent runasoriginaluser

; No [UninstallRun], no [UninstallDelete] and no HKCU [Registry] entries (R29, R30): the uninstaller runs as administrator,
; so it never deletes or writes anything in a user-writable place itself. The app's --uninstall-cleanup does that
; (started from CurUninstallStepChanged below), through pinned handles that never follow links.

[Code]
const
  { The per-user install of Plans 1-6 (PrivilegesRequired=lowest, %LOCALAPPDATA%\Programs\PC Cleaner): same AppId, HKCU. }
  OldUninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6E1B2C47-8D3A-4F59-9A2E-5C7D41B0F3A8}_is1';

{ Spec §6.6: the old per-user install is removed silently before the files are copied. It is the original user's install,
  so its own uninstaller runs with that user's (normally non-elevated) rights. A silent uninstall never deletes the data
  (%LOCALAPPDATA%\PCCleaner); its --uninstall-cleanup removes the scheduled task and the notification keys. HKCU here is
  the account that confirmed UAC: with another administrator account (over-the-shoulder) the old install is not seen and
  stays. A failure is logged and the install goes on. }
procedure RemoveOldPerUserInstall();
var
  UninstallString: String;
  ResultCode: Integer;
begin
  if not RegQueryStringValue(HKCU, OldUninstallKey, 'UninstallString', UninstallString) then
    Exit;
  UninstallString := RemoveQuotes(UninstallString);
  if not FileExists(UninstallString) then
  begin
    Log('Old per-user uninstaller not found: ' + UninstallString);
    Exit;
  end;
  try
    if ExecAsOriginalUser(UninstallString, '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE,
                          ewWaitUntilTerminated, ResultCode) then
      Log('Old per-user install removed, exit code ' + IntToStr(ResultCode))
    else
      Log('Old per-user uninstaller could not start: ' + SysErrorMessage(ResultCode));
  except
    Log('Old per-user uninstaller failed: ' + GetExceptionMessage);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
    RemoveOldPerUserInstall();
end;

{ True for the characters ElevatedEnvironment trims as blank: space, tab, LF, VT, FF, CR. }
function IsBlankChar(C: Char): Boolean;
begin
  Result := (C = ' ') or ((Ord(C) >= 9) and (Ord(C) <= 13));
end;

function TrimBlanks(const S: String): String;
var
  First, Last: Integer;
begin
  First := 1;
  Last := Length(S);
  while (First <= Last) and IsBlankChar(S[First]) do
    First := First + 1;
  while (Last >= First) and IsBlankChar(S[Last]) do
    Last := Last - 1;
  Result := Copy(S, First, Last - First + 1);
end;

{ R34: the variables ElevatedEnvironment.Switches / ElevatedEnvironment.CodePaths list, same names, same order (keep them
  in step; InstallerScriptTests compares them). A switch is off only when blank or exactly 0. }
procedure DangerousSwitches(var Names: TArrayOfString);
begin
  SetArrayLength(Names, 8);
  Names[0] := 'CORECLR_ENABLE_PROFILING';
  Names[1] := 'CORECLR_ENABLE_NOTIFICATION_PROFILERS';
  Names[2] := 'COREHOST_TRACE';
  Names[3] := 'DOTNET_HOST_TRACE';
  Names[4] := 'DOTNET_EnableEventPipe';
  Names[5] := 'COMPlus_EnableEventPipe';
  Names[6] := 'DOTNET_DbgEnableMiniDump';
  Names[7] := 'COMPlus_DbgEnableMiniDump';
end;

{ Any non-blank value counts. }
procedure DangerousCodePaths(var Names: TArrayOfString);
begin
  SetArrayLength(Names, 6);
  Names[0] := 'DOTNET_STARTUP_HOOKS';
  Names[1] := 'DOTNET_ADDITIONAL_DEPS';
  Names[2] := 'DOTNET_GCPath';
  Names[3] := 'COMPlus_GCPath';
  Names[4] := 'DOTNET_DiagnosticPorts';
  Names[5] := 'COMPlus_DiagnosticPorts';
end;

{ R32: the elevated uninstaller's environment comes partly from HKCU\Environment, which the user can write. A profiler is
  a native DLL that would load into the app as administrator before the app's own refusal could run, so the uninstaller
  checks first, with the same rules as ElevatedEnvironment.FirstDangerous: the first switch that is set, else the first
  code path that is set. '' when none. }
function FirstDangerousVariable(): String;
var
  Switches, CodePaths: TArrayOfString;
  Value: String;
  I: Integer;
begin
  Result := '';
  DangerousSwitches(Switches);
  for I := 0 to GetArrayLength(Switches) - 1 do
  begin
    Value := TrimBlanks(GetEnv(Switches[I]));
    if (Value <> '') and (Value <> '0') then
    begin
      Result := Switches[I];
      Exit;
    end;
  end;
  DangerousCodePaths(CodePaths);
  for I := 0 to GetArrayLength(CodePaths) - 1 do
    if TrimBlanks(GetEnv(CodePaths[I])) <> '' then
    begin
      Result := CodePaths[I];
      Exit;
    end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Dangerous: String;
  Params: String;
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    { The app is never started then: no data question either, and the data stays (README). }
    Dangerous := FirstDangerousVariable();
    if Dangerous <> '' then
      Log('Spruce cleanup skipped for safety: ' + Dangerous + ' is set in the environment')
    else
    begin
      { Asked before the files go: the app removes the data, so it must still be there. }
      Params := '--uninstall-cleanup';
      if (not UninstallSilent) and
         (MsgBox('Geçmiş ve ayarlar da silinsin mi?' + #13#10 + #13#10 +
                 'Kaldırılan programların yedekleri (Yedekler klasörü) silinmez.',
                 mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES) then
        Params := Params + ' --delete-data';
      { Removes the scheduled task and the notification keys, and after a yes the data folder except Yedekler, of the
        account that confirmed UAC. Non-zero exit codes: 5 = refused (unsafe environment), 6 = the data folder was not
        fully deleted. A failure or a non-zero exit never blocks the uninstall. }
      if not Exec(ExpandConstant('{app}\PcCleaner.App.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
        Log('Spruce cleanup could not start: ' + SysErrorMessage(ResultCode))
      else if ResultCode <> 0 then
        Log('Spruce cleanup exit code ' + IntToStr(ResultCode));
    end;
    { Runs either way, also when the exe cannot run the cleanup. The task may already be gone, so the result is ignored. }
    Exec(ExpandConstant('{sys}\schtasks.exe'), '/Delete /TN "PC Cleaner zamanlanmış tarama" /F', '',
      SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end;
end;
