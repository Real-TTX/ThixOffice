# Makes the Access fixtures of ThixData.Core.Tests with Microsoft's own Jet 4.0 engine (32-bit, part of Windows):
#   C:\Windows\SysWOW64\WindowsPowerShell\v1.0\powershell.exe -ExecutionPolicy Bypass -File make-fixtures.ps1
# jet4-types.mdb    every column type, defaults, required fields, validation, descriptions, indexes (unique, descending,
#                   several fields), relationships with cascades, saved queries (select, join, group, parameters, crosstab,
#                   union, update, delete, append, make-table), long memos and OLE values over several pages, NULLs, Unicode.
param([string]$Folder = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
if ([Environment]::Is64BitProcess) { throw 'Run this in the 32-bit PowerShell (SysWOW64): Jet 4.0 is 32-bit only.' }

function New-Database([string]$path) {
  if (Test-Path $path) { Remove-Item $path }
  $catalog = New-Object -ComObject ADOX.Catalog
  [void]$catalog.Create("Provider=Microsoft.Jet.OLEDB.4.0;Data Source=$path;Jet OLEDB:Engine Type=5")
  $connection = $catalog.ActiveConnection
  return @($catalog, $connection)
}

function Set-Field($recordset, [string]$name, $value) {
  $field = $recordset.Fields.Item($name)
  try { [void][System.__ComObject].InvokeMember('Value', [Reflection.BindingFlags]::SetProperty, $null, $field, [object[]]@(,$value)) } catch { throw "$name = $value : $_" }
}

function Run($connection, [string]$sql) { try { [void]$connection.Execute($sql) } catch { throw "$sql : $_" } }

$path = Join-Path $Folder 'jet4-types.mdb'
$catalog, $db = New-Database $path

Run $db "CREATE TABLE Kunden (KundenNr COUNTER CONSTRAINT PrimaryKey PRIMARY KEY, Firma TEXT(80) NOT NULL, Ort TEXT(50), PLZ TEXT(10), KundeSeit DATETIME, Stammkunde YESNO, Umsatz CURRENCY, Bewertung DOUBLE, Notiz MEMO)"
Run $db "CREATE INDEX Ort ON Kunden (Ort DESC)"
Run $db "CREATE UNIQUE INDEX FirmaOrt ON Kunden (Firma, Ort)"
Run $db "CREATE TABLE Typen (ID AUTOINCREMENT PRIMARY KEY, Klein BYTE, Kurz SMALLINT, Lang INTEGER, Einfach REAL, Doppelt FLOAT, Geld MONEY, Dezimal DECIMAL(18,4), Datum DATETIME, JaNein BIT, Kennung GUID, Zeichen TEXT(255), Langtext MEMO, Bild LONGBINARY, Binaer BINARY(16))"
Run $db "CREATE TABLE Bestellungen (BestellNr COUNTER PRIMARY KEY, KundenNr INTEGER NOT NULL, Bestelldatum DATETIME, Betrag CURRENCY, Bezahlt YESNO)"
Run $db "ALTER TABLE Bestellungen ADD CONSTRAINT KundenBestellungen FOREIGN KEY (KundenNr) REFERENCES Kunden (KundenNr) ON UPDATE CASCADE ON DELETE CASCADE"
Run $db "CREATE TABLE Leer (ID COUNTER PRIMARY KEY, Name TEXT(20))"

# rows of Kunden
$customers = @(
  @('Nordlicht Reisen GmbH', 'Hamburg', '20459', '2019-03-01 00:00:00', -1, 12345.67, 4.5, 'Lieferung an das Büro am Hafen'),
  @('Bäckerei Sonnenschein', 'München', '80331', '2020-07-15 08:30:00', -1, 980.5, 3.25, $null),
  @('Grünwerk Gartenbau', 'Köln', '50667', '2023-01-09 00:00:00', 0, 0, 5, 'Ümläute: äöüß ÄÖÜ – „Anführungszeichen“ € ✓'),
  @('Müller & Söhne KG', 'Stuttgart', '70173', '1899-12-30 14:15:00', -1, -250.75, -1.5, ''),
  @('Café Kranich', $null, $null, $null, 0, $null, $null, $null)
)
foreach ($c in $customers) {
  $rs = New-Object -ComObject ADODB.Recordset
  $rs.Open('Kunden', $db, 1, 3)
  $rs.AddNew()
  Set-Field $rs 'Firma' ($c[0])
  if ($c[1] -ne $null) { Set-Field $rs 'Ort' ($c[1]) }
  if ($c[2] -ne $null) { Set-Field $rs 'PLZ' ($c[2]) }
  if ($c[3] -ne $null) { Set-Field $rs 'KundeSeit' ([datetime]::ParseExact($c[3], 'yyyy-MM-dd HH:mm:ss', $null).ToOADate()) }
  Set-Field $rs 'Stammkunde' ([bool]($c[4] -ne 0))
  if ($c[5] -ne $null) { Set-Field $rs 'Umsatz' ([decimal]$c[5]) }
  if ($c[6] -ne $null) { Set-Field $rs 'Bewertung' ([double]$c[6]) }
  if ($c[7] -ne $null) { Set-Field $rs 'Notiz' ($c[7]) }
  $rs.Update()
  $rs.Close()
}

# Typen: extremes, a long memo over several pages, an OLE blob over several pages
$rs = New-Object -ComObject ADODB.Recordset
$rs.Open('Typen', $db, 1, 3)
$rs.AddNew()
Set-Field $rs 'Klein' ([byte]255)
Set-Field $rs 'Kurz' ([int16]-32768)
Set-Field $rs 'Lang' ([int32]2147483647)
Set-Field $rs 'Einfach' ([single]3.25)
Set-Field $rs 'Doppelt' ([double]1234567.890123)
Set-Field $rs 'Geld' ([decimal]123456789012.3456)
Set-Field $rs 'Dezimal' ([decimal]12345678901234.5678)
Set-Field $rs 'Datum' (([datetime]'2026-12-05T13:45:30').ToOADate())
Set-Field $rs 'JaNein' ($true)
Set-Field $rs 'Kennung' ('{6F9619FF-8B86-D011-B42D-00C04FC964FF}')
Set-Field $rs 'Zeichen' (('x' * 255))
Set-Field $rs 'Langtext' (((1..3000 | ForEach-Object { "Zeile $_ mit Text äöü" }) -join "`r`n"))
$bytes = New-Object byte[] 20000
for ($i = 0; $i -lt $bytes.Length; $i++) { $bytes[$i] = [byte]($i % 251) }
$rs.Fields.Item('Bild').AppendChunk($bytes)
$small = New-Object byte[] 16
for ($i = 0; $i -lt 16; $i++) { $small[$i] = [byte]($i * 16) }
$rs.Update()
$rs.AddNew()
Set-Field $rs 'Klein' ([byte]0)
Set-Field $rs 'Kurz' ([int16]32767)
Set-Field $rs 'Lang' ([int32]-2147483648)
Set-Field $rs 'Dezimal' ([decimal]-0.0001)
Set-Field $rs 'Datum' (([datetime]'1800-01-01T06:00:00').ToOADate())
Set-Field $rs 'JaNein' ($false)
Set-Field $rs 'Zeichen' ('kurz')
Set-Field $rs 'Langtext' ('Ein kurzes Memo')
$rs.Update()
$rs.AddNew()
$rs.Update()
$rs.Close()

foreach ($row in @(@(1, '2026-10-02', 120.5, -1), @(1, '2026-11-20', 75, 0), @(2, '2026-10-14', 33.33, -1), @(4, '2026-11-03', 999.99, 0))) {
  Run $db ("INSERT INTO Bestellungen (KundenNr, Bestelldatum, Betrag, Bezahlt) VALUES ({0}, #{1}#, {2}, {3})" -f $row[0], $row[1], $row[2].ToString([Globalization.CultureInfo]::InvariantCulture), $row[3])
}

# column properties through ADOX (stored in MSysObjects.LvProp)
$table = $catalog.Tables.Item('Kunden')
$table.Columns.Item('Firma').Properties.Item('Description').Value = 'Name der Firma'
$table.Columns.Item('Ort').Properties.Item('Default').Value = '"Berlin"'
$table.Columns.Item('PLZ').Properties.Item('Jet OLEDB:Column Validation Rule').Value = 'Like "#####"'
$table.Columns.Item('PLZ').Properties.Item('Jet OLEDB:Column Validation Text').Value = 'Fünf Ziffern'
$table.Columns.Item('PLZ').Properties.Item('Jet OLEDB:Allow Zero Length').Value = $false
$table.Columns.Item('Umsatz').Properties.Item('Default').Value = '0'

# saved queries
Run $db "CREATE PROCEDURE AlleKunden AS SELECT * FROM Kunden ORDER BY Firma"
Run $db "CREATE PROCEDURE KundenMitUmsatz AS SELECT Kunden.Firma, Sum(Bestellungen.Betrag) AS Summe, Count(*) AS Anzahl FROM Kunden INNER JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr WHERE Bestellungen.Bestelldatum >= #10/1/2026# GROUP BY Kunden.Firma HAVING Sum(Bestellungen.Betrag) > 50 ORDER BY Sum(Bestellungen.Betrag) DESC"
Run $db "CREATE VIEW OhneBestellung AS SELECT Kunden.Firma FROM Kunden LEFT JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr WHERE Bestellungen.BestellNr Is Null"
Run $db "CREATE PROCEDURE OrteUnion AS SELECT Ort FROM Kunden UNION SELECT 'Berlin' FROM Leer"
Run $db "CREATE PROCEDURE KundenNachOrt (WelcherOrt TEXT(50)) AS SELECT * FROM Kunden WHERE Ort = WelcherOrt"
Run $db "CREATE PROCEDURE PreiseErhoehen AS UPDATE Bestellungen SET Betrag = Betrag * 1.1 WHERE Bezahlt = False"
Run $db "CREATE PROCEDURE AlteLoeschen AS DELETE FROM Bestellungen WHERE Bestelldatum < #1/1/2020#"
Run $db "CREATE PROCEDURE Anfuegen AS INSERT INTO Leer (Name) SELECT Ort FROM Kunden WHERE Ort Is Not Null"
Run $db "CREATE PROCEDURE TabelleErstellen AS SELECT Firma, Ort INTO KundenKopie FROM Kunden"
Run $db "CREATE PROCEDURE Kreuztabelle AS TRANSFORM Sum(Betrag) AS SummeBetrag SELECT KundenNr FROM Bestellungen GROUP BY KundenNr PIVOT Format(Bestelldatum, 'yyyy-mm')"

# what Jet itself says about the queries (the reader's SQL is compared with it)
$sql = @()
foreach ($view in $catalog.Views) { $sql += "VIEW`t" + $view.Name + "`t" + ($view.Command.CommandText -replace "`r`n", ' ') }
foreach ($procedure in $catalog.Procedures) { $sql += "PROC`t" + $procedure.Name + "`t" + ($procedure.Command.CommandText -replace "`r`n", ' ') }
[IO.File]::WriteAllLines((Join-Path $Folder 'jet4-types.queries.txt'), $sql, [Text.UTF8Encoding]::new($false))

$db.Close()
[void][Runtime.InteropServices.Marshal]::ReleaseComObject($catalog)
Write-Output "written $path"

# jet4-queries.mdb: every shape of saved query in jet4-queries.sql (blocks between lines '===='; the queries are Q01, Q02 ...), made with DAO's
# CreateQueryDef as Access makes them - Jet's own rows in MSysQueries, which AccessQueryWriter is held to
$path = Join-Path $Folder 'jet4-queries.mdb'
if (Test-Path $path) { Remove-Item $path }
$engine = New-Object -ComObject DAO.DBEngine.36
$dao = $engine.CreateDatabase($path, ';LANGID=0x0409;CP=1252;COUNTRY=0', 64)
$dao.Execute('CREATE TABLE Kunden (KundenNr COUNTER CONSTRAINT PrimaryKey PRIMARY KEY, Firma TEXT(80), Ort TEXT(50), Umsatz CURRENCY, Seit DATETIME)')
$dao.Execute('CREATE TABLE Bestellungen (BestellNr COUNTER PRIMARY KEY, KundenNr INTEGER, Betrag CURRENCY, Datum DATETIME)')
$dao.Execute('CREATE TABLE Artikel (ArtikelNr COUNTER PRIMARY KEY, BestellNr INTEGER, Name TEXT(50))')
$dao.Execute('CREATE TABLE [Meine Tabelle] (ID COUNTER PRIMARY KEY, [Mein Feld] TEXT(50))')
$text = [IO.File]::ReadAllText((Join-Path $Folder 'jet4-queries.sql'), [Text.Encoding]::UTF8).Replace("`r`n", "`n")
$i = 0
foreach ($block in ($text -split "`n====`n")) {
  $block = $block.Trim("`n").Replace("`n", "`r`n")
  if ($block.Trim().Length -eq 0) { continue }
  $i++
  try { [void]$dao.CreateQueryDef(('Q{0:D2}' -f $i), $block) } catch { throw "Q$i $block : $_" }
}
$dao.Close()
Write-Output "written $path ($i queries)"
