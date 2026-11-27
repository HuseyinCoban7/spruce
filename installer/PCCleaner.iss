; PC Cleaner per-user installer (Inno Setup 6). Build with build\setup.ps1, which passes /DMyAppVersion=<csproj Version>.

#ifndef MyAppVersion
  #error MyAppVersion is not defined. Build with build\setup.ps1 (ISCC /DMyAppVersion=<version>).
#endif

[Setup]
; Inno writes the HKCU uninstall key as "<AppId>_is1" = SelfIdentity.InnoUninstallKeyName. "{{" escapes the brace.
AppId={{6E1B2C47-8D3A-4F59-9A2E-5C7D41B0F3A8}
AppName=PC Cleaner
AppVersion={#MyAppVersion}
AppPublisher=PC Cleaner
DefaultDirName={localappdata}\Programs\PC Cleaner
; Fixed per-user folder: [InstallDelete] wipes {app}\wwwroot and {app}\runtimes, which must only ever be ours.
DisableDirPage=yes
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\PcCleaner.App.exe
UninstallDisplayName=PC Cleaner
SetupIconFile=..\src\PcCleaner.App\app.ico
OutputDir=..\artifacts
OutputBaseFilename=PCCleaner-Setup-{#MyAppVersion}
; The app holds Local\PCCleaner.UI / Local\PCCleaner.Headless; unprefixed names resolve to the same session namespace.
AppMutex=PCCleaner.UI,PCCleaner.Headless
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[Messages]
; AppMutex hits: the window may be closed while a scheduled scan still runs in the background, so name both.
SetupAppRunningError=PC Cleaner açık ya da arka planda tarama yapıyor.%n%nDevam etmek için PC Cleaner'ı kapat (arka plandaki taramanın bitmesini bekle) ve Tamam'a bas. Vazgeçmek için İptal'e bas.
UninstallAppRunningError=PC Cleaner açık ya da arka planda tarama yapıyor.%n%nDevam etmek için PC Cleaner'ı kapat (arka plandaki taramanın bitmesini bekle) ve Tamam'a bas. Vazgeçmek için İptal'e bas.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[InstallDelete]
; Hashed UI bundles and the old runtimes\ folder from earlier builds would otherwise pile up across updates.
Type: filesandordirs; Name: "{app}\wwwroot"
Type: filesandordirs; Name: "{app}\runtimes"

[Files]
Source: "..\artifacts\publish\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\PC Cleaner"; Filename: "{app}\PcCleaner.App.exe"; AppUserModelID: "PcCleaner.App"
Name: "{autodesktop}\PC Cleaner"; Filename: "{app}\PcCleaner.App.exe"; AppUserModelID: "PcCleaner.App"; Tasks: desktopicon

[Registry]
; Fallback for an uninstall where the exe cannot run --uninstall-cleanup: never created here, only removed.
Root: HKCU; Subkey: "Software\Classes\pccleaner"; Flags: uninsdeletekey dontcreatekey
Root: HKCU; Subkey: "Software\Classes\AppUserModelId\PcCleaner.App"; Flags: uninsdeletekey dontcreatekey

[Run]
Filename: "{app}\PcCleaner.App.exe"; Description: "PC Cleaner'ı başlat"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Runs before the files are removed: deletes the scheduled task and the notification/protocol keys.
Filename: "{app}\PcCleaner.App.exe"; Parameters: "--uninstall-cleanup"; Flags: runhidden waituntilterminated; RunOnceId: "CleanupTaskAndKeys"

[Code]
const
  { FILE_ATTRIBUTE_REPARSE_POINT: junctions and symbolic links, which are removed, never descended. }
  ReparsePointAttribute = $400;

function DesktopRuntime10Installed(): Boolean;
var
  FindRec: TFindRec;
begin
  Result := False;
  if FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), FindRec) then
  begin
    try
      repeat
        if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
          Result := True;
      until Result or not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

function InitializeSetup(): Boolean;
begin
  Result := DesktopRuntime10Installed();
  if not Result then
    SuppressibleMsgBox('PC Cleaner için .NET 10 Masaüstü Çalışma Ortamı gerekiyor. ' +
      'https://dotnet.microsoft.com/download/dotnet/10.0 adresinden kurup setup''ı yeniden çalıştır.',
      mbError, MB_OK, IDOK);
end;

{ Deletes everything under %LOCALAPPDATA%\PCCleaner except the Yedekler folder (registry backups of removed programs).
  PCCLEANER_DATA_DIR is deliberately ignored: the uninstaller only cleans the default data folder. }
procedure DeleteUserDataExceptBackups();
var
  DataDir: String;
  ItemPath: String;
  FindRec: TFindRec;
begin
  DataDir := ExpandConstant('{localappdata}\PCCleaner');
  if FindFirst(DataDir + '\*', FindRec) then
  begin
    try
      repeat
        if (FindRec.Name <> '.') and (FindRec.Name <> '..') and (CompareText(FindRec.Name, 'Yedekler') <> 0) then
        begin
          ItemPath := DataDir + '\' + FindRec.Name;
          if (FindRec.Attributes and ReparsePointAttribute) <> 0 then
          begin
            { Remove only the link itself; its target may lie outside the data folder. }
            if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
              RemoveDir(ItemPath)
            else
              DeleteFile(ItemPath);
          end
          else if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
            DelTree(ItemPath, True, True, True)
          else
            DeleteFile(ItemPath);
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
  { Fails harmlessly while Yedekler (or anything that could not be deleted) remains. }
  RemoveDir(DataDir);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    { Fallback for when the exe cannot run --uninstall-cleanup. The task may already be gone, so the result is ignored. }
    Exec(ExpandConstant('{sys}\schtasks.exe'), '/Delete /TN "PC Cleaner zamanlanmış tarama" /F', '',
      SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end;
  if CurUninstallStep = usPostUninstall then
  begin
    if (not UninstallSilent) and
       (MsgBox('Geçmiş ve ayarlar da silinsin mi?' + #13#10 + #13#10 +
               'Kaldırılan programların yedekleri (Yedekler klasörü) silinmez.',
               mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES) then
      DeleteUserDataExceptBackups();
  end;
end;
