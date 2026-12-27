; FCAD 3D Viewer 1.0.0 Installer Script (Inno Setup 6)

#define MyAppName "FCAD 3D Viewer"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "Printed Fire LLC"
#define MyAppExeName "FCAD3DViewer.exe"
#define DotNetDownloadUrl "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe"

[Setup]
AppId={{7E3B9C1A-4F2D-4A8E-9C6B-2D1E5F8A3B4C}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL=https://fantasycad.com
VersionInfoCompany={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}.0
VersionInfoProductVersion={#MyAppVersion}.0
VersionInfoCopyright=Copyright (C) 2027 Printed Fire LLC. All rights reserved.
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=..\dist
OutputBaseFilename=FCAD3DViewer-Setup-{#MyAppVersion}
SetupIconFile=..\Assets\FCAD3DViewer.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\Assets\FCAD3DViewer.ico"; DestDir: "{app}"; DestName: "FCAD-Logo.ico"; Flags: ignoreversion
Source: "..\publish\FCAD3DViewer.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\publish\glfw3.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\publish\FCAD3DViewer.ThumbnailHandler.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\publish\FCAD3DViewer.ThumbnailHandler.comhost.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\publish\FCAD3DViewer.ThumbnailHandler.deps.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\publish\FCAD3DViewer.ThumbnailHandler.runtimeconfig.json"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--release-defaults"; Flags: runhidden waituntilterminated; Check: not ShouldEnableDefaults
Filename: "{app}\{#MyAppExeName}"; Parameters: "--disable-thumbnails"; Flags: runhidden waituntilterminated; Check: not ShouldEnableIcons
Filename: "{app}\{#MyAppExeName}"; Parameters: "--register"; Flags: runhidden waituntilterminated; Check: ShouldRegisterBoth
Filename: "{app}\{#MyAppExeName}"; Parameters: "--register-defaults"; Flags: runhidden waituntilterminated; Check: ShouldRegisterDefaultsOnly
Filename: "{app}\{#MyAppExeName}"; Parameters: "--register-thumbnails"; Flags: runhidden waituntilterminated; Check: ShouldRegisterThumbnailsOnly
Filename: "{app}\{#MyAppExeName}"; Parameters: "--refresh-cached-models"; Flags: runhidden nowait; Check: ShouldEnableIcons
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--unregister"; Flags: runhidden waituntilterminated; RunOnceId: "UnregisterFCAD3DViewer"

[Code]
type
  TChooseColor = record
    lStructSize: DWORD;
    hwndOwner: HWND;
    hInstance: HWND;
    rgbResult: DWORD;
    lpCustColors: LongInt;
    Flags: DWORD;
    lCustData: LongInt;
    lpfnHook: LongInt;
    lpTemplateName: LongInt;
  end;

function ChooseColorW(var lpcc: TChooseColor): BOOL;
  external 'ChooseColorW@comdlg32.dll stdcall';
function LocalAlloc(uFlags: UINT; uBytes: DWORD): LongInt;
  external 'LocalAlloc@kernel32.dll stdcall';
function LocalFree(hMem: LongInt): LongInt;
  external 'LocalFree@kernel32.dll stdcall';

const
  CC_RGBINIT = $00000001;
  CC_FULLOPEN = $00000002;
  LPTR = $0040;

var
  OptionsPage: TWizardPage;
  ChkDefaultViewer: TNewCheckBox;
  ChkPreviewIcons: TNewCheckBox;
  LblColorSection: TNewStaticText;
  ColorPreviewPanel: TPanel;
  LblHexColor: TNewStaticText;
  CmbColorPreset: TNewComboBox;
  BtnCustomColor: TNewButton;
  LblColorNote: TNewStaticText;
  SelectedR, SelectedG, SelectedB: Byte;
  CustomColors: array[0..15] of DWORD;
  DownloadPage: TDownloadWizardPage;
  NeedsDotNet: Boolean;

function IsDotNet10DesktopInstalled(): Boolean;
var
  FindRec: TFindRec;
  SearchPath: String;
  ValueNames: TArrayOfString;
  I: Integer;
begin
  Result := False;

  // Check 64-bit Program Files shared runtime directory
  SearchPath := ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*');
  if FindFirst(SearchPath, FindRec) then
  begin
    try
      Result := True;
    finally
      FindClose(FindRec);
    end;
    Exit;
  end;

  // Fallback: check registry for installed x64 WindowsDesktop runtime 10.x
  if RegGetValueNames(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App', ValueNames) then
  begin
    for I := 0 to GetArrayLength(ValueNames) - 1 do
    begin
      if Pos('10.', ValueNames[I]) = 1 then
      begin
        Result := True;
        Exit;
      end;
    end;
  end;
end;

function RgbToColorRef(R, G, B: Byte): DWORD;
begin
  Result := DWORD(R) or (DWORD(G) shl 8) or (DWORD(B) shl 16);
end;

function RgbToRegistryDword(R, G, B: Byte): Cardinal;
begin
  Result := (Cardinal(R) shl 16) or (Cardinal(G) shl 8) or Cardinal(B);
end;

procedure UpdateColorUI();
begin
  ColorPreviewPanel.Color := RgbToColorRef(SelectedR, SelectedG, SelectedB);
  LblHexColor.Caption := Format('#%.2X%.2X%.2X', [SelectedR, SelectedG, SelectedB]);
end;

procedure UpdateColorControlsEnabled();
var
  En: Boolean;
begin
  En := ChkPreviewIcons.Checked;
  LblColorSection.Enabled := En;
  CmbColorPreset.Enabled := En;
  BtnCustomColor.Enabled := En;
  LblHexColor.Enabled := En;
  LblColorNote.Enabled := En;
end;

procedure ChkPreviewIconsClick(Sender: TObject);
begin
  UpdateColorControlsEnabled();
end;

procedure CmbColorPresetChange(Sender: TObject);
begin
  case CmbColorPreset.ItemIndex of
    0: begin SelectedR := $52; SelectedG := $85; SelectedB := $C7; end; // Steel Blue
    1: begin SelectedR := $B8; SelectedG := $C0; SelectedB := $CC; end; // Silver Clay
    2: begin SelectedR := $2C; SelectedG := $C4; SelectedB := $E8; end; // Electric Cyan
    3: begin SelectedR := $D9; SelectedG := $A8; SelectedB := $4E; end; // Gold Brass
    4: begin SelectedR := $38; SelectedG := $B2; SelectedB := $7A; end; // Emerald
    5: begin SelectedR := $D9; SelectedG := $4A; SelectedB := $5A; end; // Crimson
    6: begin SelectedR := $8E; SelectedG := $64; SelectedB := $E0; end; // Violet
    7: begin SelectedR := $E6; SelectedG := $7A; SelectedB := $35; end; // Sunset Orange
    8: begin SelectedR := $56; SelectedG := $60; SelectedB := $70; end; // Charcoal
  end;
  UpdateColorUI();
end;

procedure BtnCustomColorClick(Sender: TObject);
var
  CC: TChooseColor;
  CustColorsPtr: LongInt;
  C: DWORD;
begin
  CustColorsPtr := LocalAlloc(LPTR, 64);
  if CustColorsPtr = 0 then
    Exit;

  try
    CC.lStructSize := SizeOf(CC);
    CC.hwndOwner := WizardForm.Handle;
    CC.hInstance := 0;
    CC.rgbResult := RgbToColorRef(SelectedR, SelectedG, SelectedB);
    CC.lpCustColors := CustColorsPtr;
    CC.Flags := CC_RGBINIT or CC_FULLOPEN;
    CC.lCustData := 0;
    CC.lpfnHook := 0;
    CC.lpTemplateName := 0;

    if ChooseColorW(CC) then
    begin
      C := CC.rgbResult;
      SelectedR := Byte(C and $FF);
      SelectedG := Byte((C shr 8) and $FF);
      SelectedB := Byte((C shr 16) and $FF);
      CmbColorPreset.ItemIndex := 9; // Custom
      UpdateColorUI();
    end;
  finally
    LocalFree(CustColorsPtr);
  end;
end;

procedure InitializeWizard();
var
  TopY: Integer;
  Previous: Cardinal;
  Assoc: String;
begin
  NeedsDotNet := not IsDotNet10DesktopInstalled();

  // Default color: Steel Blue (#5285C7)
  SelectedR := $52;
  SelectedG := $85;
  SelectedB := $C7;

  DownloadPage := CreateDownloadPage(
    'Installing .NET 10.0 Desktop Runtime',
    'FCAD 3D Viewer requires the Microsoft .NET 10.0 Windows Desktop Runtime (x64). Downloading now...',
    nil);

  OptionsPage := CreateCustomPage(
    wpSelectTasks,
    'Viewer & 3D Preview Icon Options',
    'Choose how FCAD 3D Viewer integrates with Windows Explorer.');

  TopY := ScaleY(4);

  ChkDefaultViewer := TNewCheckBox.Create(OptionsPage);
  ChkDefaultViewer.Parent := OptionsPage.Surface;
  ChkDefaultViewer.Left := 0;
  ChkDefaultViewer.Top := TopY;
  ChkDefaultViewer.Width := OptionsPage.SurfaceWidth;
  ChkDefaultViewer.Height := ScaleY(22);
  ChkDefaultViewer.Caption := 'Make FCAD 3D Viewer the default viewer for 3D models (.fcad, .stl, .obj, .3mf, .ply, .glb, .gltf)';
  ChkDefaultViewer.Checked := True;
  TopY := TopY + ScaleY(28);

  ChkPreviewIcons := TNewCheckBox.Create(OptionsPage);
  ChkPreviewIcons.Parent := OptionsPage.Surface;
  ChkPreviewIcons.Left := 0;
  ChkPreviewIcons.Top := TopY;
  ChkPreviewIcons.Width := OptionsPage.SurfaceWidth;
  ChkPreviewIcons.Height := ScaleY(22);
  ChkPreviewIcons.Caption := 'Enable Explorer thumbnails';
  ChkPreviewIcons.Checked := True;
  if RegQueryDWordValue(HKCU, 'Software\FCAD3DViewer', 'ThumbnailColor', Previous) then
  begin
    ChkPreviewIcons.Checked := RegQueryStringValue(HKCU, 'Software\Classes\.stl\ShellEx\{E357FCCD-A995-4576-B01F-234630154E96}', '', Assoc) and (CompareText(Assoc, '{A47E5C8B-9F2D-4C1E-8B3A-6D1F2E4C9A71}') = 0);
    ChkDefaultViewer.Checked := RegQueryStringValue(HKCU, 'Software\Classes\.stl', '', Assoc) and (CompareText(Assoc, 'FCAD3DViewer.stl') = 0);
  end;
  ChkPreviewIcons.OnClick := @ChkPreviewIconsClick;
  TopY := TopY + ScaleY(36);

  LblColorSection := TNewStaticText.Create(OptionsPage);
  LblColorSection.Parent := OptionsPage.Surface;
  LblColorSection.Left := ScaleX(18);
  LblColorSection.Top := TopY;
  LblColorSection.Caption := 'Color for uncolored models:';
  LblColorSection.Font.Style := [fsBold];
  TopY := TopY + ScaleY(22);

  ColorPreviewPanel := TPanel.Create(OptionsPage);
  ColorPreviewPanel.Parent := OptionsPage.Surface;
  ColorPreviewPanel.Left := ScaleX(18);
  ColorPreviewPanel.Top := TopY;
  ColorPreviewPanel.Width := ScaleX(44);
  ColorPreviewPanel.Height := ScaleY(44);
  ColorPreviewPanel.BevelOuter := bvLowered;
  ColorPreviewPanel.ParentBackground := False;

  CmbColorPreset := TNewComboBox.Create(OptionsPage);
  CmbColorPreset.Parent := OptionsPage.Surface;
  CmbColorPreset.Left := ScaleX(74);
  CmbColorPreset.Top := TopY;
  CmbColorPreset.Width := ScaleX(170);
  CmbColorPreset.Style := csDropDownList;
  CmbColorPreset.Items.Add('Steel Blue (Default)');
  CmbColorPreset.Items.Add('Silver Clay');
  CmbColorPreset.Items.Add('Electric Cyan');
  CmbColorPreset.Items.Add('Gold Brass');
  CmbColorPreset.Items.Add('Emerald');
  CmbColorPreset.Items.Add('Crimson');
  CmbColorPreset.Items.Add('Violet');
  CmbColorPreset.Items.Add('Sunset Orange');
  CmbColorPreset.Items.Add('Charcoal');
  CmbColorPreset.Items.Add('Custom Color');
  CmbColorPreset.ItemIndex := 0;
  if RegQueryDWordValue(HKCU, 'Software\FCAD3DViewer', 'ThumbnailColor', Previous) then
  begin
    SelectedR := (Previous shr 16) and $FF;
    SelectedG := (Previous shr 8) and $FF;
    SelectedB := Previous and $FF;
    CmbColorPreset.ItemIndex := 9;
  end;
  CmbColorPreset.OnChange := @CmbColorPresetChange;

  BtnCustomColor := TNewButton.Create(OptionsPage);
  BtnCustomColor.Parent := OptionsPage.Surface;
  BtnCustomColor.Left := ScaleX(254);
  BtnCustomColor.Top := TopY - ScaleY(1);
  BtnCustomColor.Width := ScaleX(135);
  BtnCustomColor.Height := ScaleY(24);
  BtnCustomColor.Caption := 'Pick Custom Color...';
  BtnCustomColor.OnClick := @BtnCustomColorClick;

  LblHexColor := TNewStaticText.Create(OptionsPage);
  LblHexColor.Parent := OptionsPage.Surface;
  LblHexColor.Left := ScaleX(74);
  LblHexColor.Top := TopY + ScaleY(28);
  LblHexColor.Caption := '#5285C7';
  TopY := TopY + ScaleY(56);

  LblColorNote := TNewStaticText.Create(OptionsPage);
  LblColorNote.Parent := OptionsPage.Surface;
  LblColorNote.Left := ScaleX(18);
  LblColorNote.Top := TopY;
  LblColorNote.Width := OptionsPage.SurfaceWidth - ScaleX(18);
  LblColorNote.Height := ScaleY(48);
  LblColorNote.WordWrap := True;
  LblColorNote.Caption := 'Models keep their own colors. You may need to restart your computer for all icon changes to take effect.';

  UpdateColorUI();
  UpdateColorControlsEnabled();
end;

function ShouldEnableDefaults(): Boolean;
begin
  Result := ChkDefaultViewer.Checked;
end;

function ShouldEnableIcons(): Boolean;
begin
  Result := ChkPreviewIcons.Checked;
end;

function ShouldRegisterBoth(): Boolean;
begin
  Result := ChkDefaultViewer.Checked and ChkPreviewIcons.Checked;
end;

function ShouldRegisterDefaultsOnly(): Boolean;
begin
  Result := ChkDefaultViewer.Checked and (not ChkPreviewIcons.Checked);
end;

function ShouldRegisterThumbnailsOnly(): Boolean;
begin
  Result := (not ChkDefaultViewer.Checked) and ChkPreviewIcons.Checked;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  InstallerPath: String;
  ResultCode: Integer;
begin
  Result := True;

  if (CurPageID = wpReady) and NeedsDotNet then
  begin
    DownloadPage.Clear;
    DownloadPage.Add('{#DotNetDownloadUrl}', 'dotnet-desktop-runtime-10-win-x64.exe', '');
    DownloadPage.Show;
    try
      try
        DownloadPage.Download;
        InstallerPath := ExpandConstant('{tmp}\dotnet-desktop-runtime-10-win-x64.exe');
        if not Exec(InstallerPath, '/install /passive /norestart', '', SW_SHOW, ewWaitUntilTerminated, ResultCode) then
        begin
          MsgBox('Failed to launch the .NET 10.0 Desktop Runtime installer. Please install .NET 10.0 Desktop Runtime (x64) manually.', mbError, MB_OK);
          Result := False;
        end
        else if (ResultCode <> 0) and (ResultCode <> 3010) then
        begin
          MsgBox(Format('.NET 10.0 Desktop Runtime installation returned code %d. You may need to install it manually.', [ResultCode]), mbError, MB_OK);
          Result := False;
        end
        else
        begin
          NeedsDotNet := False;
        end;
      except
        if DownloadPage.AbortedByUser then
          Log('Aborted by user.')
        else
          SuppressibleMsgBox(AddPeriod(GetExceptionMessage), mbCriticalError, MB_OK, IDOK);
        Result := False;
      end;
    finally
      DownloadPage.Hide;
    end;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    RegWriteDWordValue(
      HKCU,
      'Software\FCAD3DViewer',
      'ThumbnailColor',
      RgbToRegistryDword(SelectedR, SelectedG, SelectedB));
  end;
end;
