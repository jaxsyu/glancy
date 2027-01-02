// Per-user integration only. No UserChoice writes and no change to an
// extension's default value. Keep a receipt for each value we created.
// Always derive cleanup targets from this code, never from registry data.
const
  State = 'Software\Glancy\ReaderRegistration';
  Classes = 'Software\Classes\';
  Capabilities = 'Software\Glancy\Capabilities';
  PreviewList = 'Software\Microsoft\Windows\CurrentVersion\PreviewHandlers';
  StreamPreviewId = '{D2C35586-06C9-4119-B375-D90F59138718}';
  PreviewId = '{76E8655F-B544-4AC7-A2DC-31879C77F8C1}';
  PreviewHost = '{6D2B5079-2F0B-48DD-AB7F-97CEC514D30B}';
  PreviewInterface = '{8895B1C6-B41F-4C1C-A562-0D564250836F}';
  ExtHandlers = '\shellex\{8895B1C6-B41F-4C1C-A562-0D564250836F}';
  ExeClass = 'Applications\Glancy.exe';
  OpenVerb = '\shell\open\command';
  AssocStrShellExtension = 16;
var
  Failed: Boolean;

function AssocQueryString(Flags, Kind: Cardinal; Assoc, Extra, Buffer: String; var Count: Cardinal): Integer;
  external 'AssocQueryStringW@shlwapi.dll stdcall';

function CurrentOwner: Boolean;
var
  Folder: String;
begin
  Result := RegQueryStringValue(HKCU, State, 'Root', Folder) and
    (CompareText(Folder, ExpandConstant('{app}')) = 0);
end;

function Owned(Key, Name, Expected: String): Boolean;
var
  Saved, Actual: String;
begin
  Result := RegQueryStringValue(HKCU, State, 'V|' + Key + '|' + Name, Saved) and
    (Saved = Expected) and RegQueryStringValue(HKCU, Key, Name, Actual) and (Actual = Expected);
end;

procedure RecordKeys(Key: String);
begin
  while (Length(Key) > Length('Software')) and not RegKeyExists(HKCU, Key) do
  begin
    if not RegWriteStringValue(HKCU, State, 'K|' + Key, '') then Failed := True;
    Key := ExtractFileDir(Key);
  end;
end;

procedure Prune(Key: String);
begin
  while (Length(Key) > Length('Software')) and RegValueExists(HKCU, State, 'K|' + Key) do
  begin
    if RegKeyExists(HKCU, Key) and not RegDeleteKeyIfEmpty(HKCU, Key) then Break;
    RegDeleteValue(HKCU, State, 'K|' + Key);
    Key := ExtractFileDir(Key);
  end;
end;

procedure Bind(Add: Boolean; Key, Name, Data: String);
var
  Mark: String;
begin
  Mark := 'V|' + Key + '|' + Name;
  if Add then
  begin
    if RegValueExists(HKCU, Key, Name) then
    begin
      if not Owned(Key, Name, Data) then
      begin
        RegDeleteValue(HKCU, State, Mark);
        Failed := True;
      end;
      Exit;
    end;
    RecordKeys(Key);
    if not RegWriteStringValue(HKCU, State, Mark, Data) then
    begin
      Failed := True;
      Exit;
    end;
    if not RegWriteStringValue(HKCU, Key, Name, Data) then
    begin
      RegDeleteValue(HKCU, State, Mark);
      Failed := True;
    end;
  end
  else if RegValueExists(HKCU, State, Mark) then
  begin
    if Owned(Key, Name, Data) then
      if not RegDeleteValue(HKCU, Key, Name) then
      begin
        Failed := True;
        Exit;
      end;
    RegDeleteValue(HKCU, State, Mark);
    Prune(Key);
  end;
end;

function Verb: String;
begin
  Result := '"' + ExpandConstant('{app}\Glancy.exe') + '" "%1"';
end;

function ProgramId(Ext: String): String;
begin
  Result := 'Glancy.Reader' + Ext;
end;

function CanUseClass(ProgId: String): Boolean;
begin
  Result := (not RegKeyExists(HKCR, ProgId)) or Owned(Classes + ProgId + OpenVerb, '', Verb);
end;

// A third-party handler can outlive our uninstall, then leave an empty
// per-user ProgID behind. Reuse only that empty container. RecordKeys
// must not mark the pre-existing key for deletion on the next uninstall.
function EmptyUserFileType(Id: String): Boolean;
var
  Values, Subkeys: TArrayOfString;
begin
  Result := not RegKeyExists(HKLM, Classes + Id) and
    RegGetValueNames(HKCU, Classes + Id, Values) and (GetArrayLength(Values) = 0) and
    RegGetSubkeyNames(HKCU, Classes + Id, Subkeys) and (GetArrayLength(Subkeys) = 0);
end;

procedure FileType(Add: Boolean; Ext, LabelText: String);
var
  Id, Key: String;
begin
  Id := ProgramId(Ext);
  if Add and not CanUseClass(Id) and not EmptyUserFileType(Id) then
  begin
    Failed := True;
    Exit;
  end;
  Key := Classes + Id;
  Bind(Add, Key, '', LabelText);
  Bind(Add, Key + '\DefaultIcon', '', ExpandConstant('"{app}\Glancy.exe",0'));
  Bind(Add, Key + OpenVerb, '', Verb);
  Bind(Add, Classes + Ext + '\OpenWithProgids', Id, '');
  Bind(Add, Classes + ExeClass + '\SupportedTypes', Ext, '');
  Bind(Add, Capabilities + '\FileAssociations', Ext, Id);
end;

function CanUseCapabilities: Boolean;
begin
  Result := False;
  if RegValueExists(HKLM, 'Software\RegisteredApplications', 'Glancy') then Exit;
  if RegValueExists(HKCU, 'Software\RegisteredApplications', 'Glancy') and
      not Owned('Software\RegisteredApplications', 'Glancy', Capabilities) then Exit;
  if RegKeyExists(HKCU, Capabilities) and
      (not Owned(Capabilities, 'ApplicationName', 'Glancy') or
       not Owned(Capabilities, 'ApplicationDescription', 'Glancy · Markdown & PDF') or
       not Owned(Capabilities, 'ApplicationIcon', ExpandConstant('"{app}\Glancy.exe",0'))) then Exit;
  Result := True;
end;

procedure RegisterReader(Add: Boolean);
begin
  if Add and (not CanUseClass(ExeClass) or not CanUseCapabilities) then
  begin
    Failed := True;
    Exit;
  end;
  Bind(Add, Classes + ExeClass, 'FriendlyAppName', 'Glancy');
  Bind(Add, Classes + ExeClass + OpenVerb, '', Verb);
  Bind(Add, Capabilities, 'ApplicationName', 'Glancy');
  Bind(Add, Capabilities, 'ApplicationDescription', 'Glancy · Markdown & PDF');
  Bind(Add, Capabilities, 'ApplicationIcon', ExpandConstant('"{app}\Glancy.exe",0'));
  FileType(Add, '.md', 'Markdown');
  FileType(Add, '.markdown', 'Markdown');
  FileType(Add, '.pdf', 'PDF');
  Bind(Add, 'Software\RegisteredApplications', 'Glancy', Capabilities);
end;

// Check the merged association, the active ProgID and every direct slot
// we would write. An existing handler always takes precedence.
function FreeSlot(Kind: String): Boolean;
var
  Key: String;
begin
  Key := Kind + ExtHandlers;
  Result := (not RegValueExists(HKLM, Classes + Key, '')) and
    ((not RegValueExists(HKCR, Key, '')) or Owned(Classes + Key, '', PreviewId) or
      Owned(Classes + Key, '', StreamPreviewId));
end;

function CanPreview(Ext: String): Boolean;
var
  ProgId, Buffer, Choice: String;
  Count: Cardinal;
  Status: Integer;
begin
  Result := False;
  if not Owned(Classes + ProgramId(Ext) + OpenVerb, '', Verb) then Exit;
  if not FreeSlot(Ext) or not FreeSlot(ProgramId(Ext)) or
     not FreeSlot('SystemFileAssociations\' + Ext) then Exit;
  if RegQueryStringValue(HKCR, Ext, '', ProgId) and (ProgId <> '') and not FreeSlot(ProgId) then Exit;
  if RegQueryStringValue(HKCR, Ext, 'PerceivedType', ProgId) and (ProgId <> '') and
     not FreeSlot('SystemFileAssociations\' + ProgId) then Exit;
  Choice := 'Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\' + Ext + '\UserChoice';
  if RegQueryStringValue(HKCU, Choice, 'ProgId', ProgId) and (ProgId <> '') and not FreeSlot(ProgId) then Exit;
  Count := 128;
  SetLength(Buffer, Count);
  Status := AssocQueryString(0, AssocStrShellExtension, Ext, PreviewInterface, Buffer, Count);
  if Status = 0 then
  begin
    if Count > 1 then
    begin
      Buffer := Copy(Buffer, 1, Count - 1);
      Result := (CompareText(Buffer, PreviewId) = 0) or
        ((CompareText(Buffer, StreamPreviewId) = 0) and
         (Owned(Classes + Ext + ExtHandlers, '', StreamPreviewId) or
          Owned(Classes + ProgramId(Ext) + ExtHandlers, '', StreamPreviewId)));
    end;
    Exit;
  end;
  // No association is normal. Do not override an inaccessible result.
  Log('Preview query ' + Ext + ' HRESULT ' + IntToStr(Status));
  // HRESULT_FROM_WIN32 FILE_NOT_FOUND, PATH_NOT_FOUND, NO_ASSOCIATION, NOT_FOUND.
  Result := (Status = -2147024894) or (Status = -2147024893) or
    (Status = -2147023741) or (Status = -2147023728);
end;

procedure Handler(Add: Boolean; Id: String);
var
  Key: String;
begin
  Key := Classes + 'CLSID\' + Id;
  Bind(Add, Key, '', 'Glancy Markdown Preview');
  Bind(Add, Key, 'AppID', PreviewHost);
  Bind(Add, Key + '\InprocServer32', 'ThreadingModel', 'Apartment');
  Bind(Add, Key + '\InprocServer32', '', ExpandConstant('{app}\Glancy.PreviewHandler.dll'));
  Bind(Add, PreviewList, Id, 'Glancy Markdown Preview');
end;

procedure PreviewSlot(Add: Boolean; Key: String);
begin
  // Replace only an exact route for which this installation has a receipt.
  if Owned(Key, '', StreamPreviewId) then Bind(False, Key, '', StreamPreviewId);
  if not Failed or not Add then Bind(Add, Key, '', PreviewId);
end;

procedure Route(Add: Boolean; Ext: String);
begin
  PreviewSlot(Add, Classes + Ext + ExtHandlers);
  PreviewSlot(Add, Classes + ProgramId(Ext) + ExtHandlers);
end;

function RegisterPreview(Add: Boolean): Boolean;
var
  ShortExt, LongExt, ReaderFailure: Boolean;
  PreviewClass: String;
begin
  PreviewClass := 'CLSID\' + PreviewId;
  ShortExt := False;
  LongExt := False;
  ReaderFailure := Failed;
  Failed := False;
  if Add and (not RegKeyExists(HKCR, PreviewClass) or
    Owned(Classes + PreviewClass + '\InprocServer32', '', ExpandConstant('{app}\Glancy.PreviewHandler.dll'))) then
  begin
    ShortExt := CanPreview('.md');
    LongExt := CanPreview('.markdown');
  end;
  if ShortExt or LongExt then Handler(True, PreviewId);
  if not Failed then
  begin
    Route(ShortExt, '.md');
    Route(LongExt, '.markdown');
  end;
  if Failed or not (ShortExt or LongExt) then
  begin
    Route(False, '.md');
    Route(False, '.markdown');
    Handler(False, PreviewId);
  end;
  Handler(False, StreamPreviewId);
  Result := ShortExt and LongExt and not Failed;
  Failed := Failed or ReaderFailure;
end;

procedure Warn(MessageName: String);
var
  Description: String;
begin
  Description := CustomMessage(MessageName);
  Log(Description);
  SuppressibleMsgBox(Description, mbInformation, MB_OK, IDOK);
end;

// Never terminate Explorer, a shared surrogate, or a user's active reader.
// Opening existing executables for exclusive write neither creates nor
// truncates them. A mapped image cannot be opened this way on Windows.
function Busy(Name: String): Boolean;
var
  Path: String;
  FileStream: TFileStream;
begin
  Result := False;
  Path := ExpandConstant('{app}\') + Name;
  if not FileExists(Path) then Exit;
  try
    FileStream := TFileStream.Create(Path, fmOpenWrite or fmShareExclusive);
    FileStream.Free;
  except
    Result := True;
  end;
end;

function ReaderBusy: Boolean;
begin
  Result := Busy('Glancy.exe') or Busy('Glancy.Preview.exe') or
    Busy('Glancy.PreviewHandler.dll') or Busy('Glancy.Render.exe');
end;

function EmptyTarget: Boolean;
var
  Item: TFindRec;
  Folder: String;
begin
  Folder := ExpandConstant('{app}');
  Result := not FileOrDirExists(Folder);
  if Result then Exit;
  if not FindFirst(AddBackslash(Folder) + '*', Item) then Exit;
  try
    repeat
      if (Item.Name <> '.') and (Item.Name <> '..') then Exit;
    until not FindNext(Item);
    Result := True;
  finally
    FindClose(Item);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not CurrentOwner then
  begin
    if RegKeyExists(HKCU, State) then Result := CustomMessage('OldLocation')
    else if not EmptyTarget or FileOrDirExists(ExpandConstant('{userprograms}\Glancy.lnk')) then
      Result := CustomMessage('Occupied');
  end
  else if ReaderBusy then Result := CustomMessage('CloseReader');
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Requested, Complete: Boolean;
begin
  if CurStep <> ssPostInstall then Exit;
  if not RegKeyExists(HKCU, 'Software\Glancy') then
    RegWriteStringValue(HKCU, State, 'CreatedRoot', '1');
  if not RegWriteStringValue(HKCU, State, 'Root', ExpandConstant('{app}')) then
  begin
    Warn('IntegrationFailed');
    Exit;
  end;
  Failed := False;
  RegisterReader(True);
  Requested := WizardIsTaskSelected('preview');
  Complete := RegisterPreview(Requested);
  if Failed then Warn('IntegrationFailed')
  else if Requested and not Complete then Warn('PreviewSkipped');
end;

function InitializeUninstall: Boolean;
begin
  Result := not ReaderBusy;
  if not Result then Warn('CloseReader');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Names: TArrayOfString;
  CreatedRoot: Boolean;
  I: Integer;
begin
  if CurUninstallStep <> usUninstall then Exit;
  if not CurrentOwner then Exit;
  Failed := False;
  RegisterPreview(False);
  RegisterReader(False);
  if Failed then
  begin
    Warn('UnregisterFailed');
    Exit;
  end;
  // If a key gained other values after setup, keep the key. Forget only
  // the private markers. User preferences and reading data stay untouched.
  if RegGetValueNames(HKCU, State, Names) then
    for I := 0 to GetArrayLength(Names) - 1 do
      if Copy(Names[I], 1, 2) = 'K|' then RegDeleteValue(HKCU, State, Names[I]);
  CreatedRoot := RegValueExists(HKCU, State, 'CreatedRoot');
  if CreatedRoot then RegDeleteValue(HKCU, State, 'CreatedRoot');
  RegDeleteValue(HKCU, State, 'Root');
  RegDeleteKeyIfEmpty(HKCU, State);
  if CreatedRoot then RegDeleteKeyIfEmpty(HKCU, 'Software\Glancy');
end;
