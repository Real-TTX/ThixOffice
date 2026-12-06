SELECT * FROM Kunden;
====
SELECT Firma, Ort FROM Kunden ORDER BY Firma, Ort DESC;
====
SELECT DISTINCT Ort FROM Kunden;
====
SELECT DISTINCTROW Kunden.Firma FROM Kunden;
====
SELECT TOP 5 Firma FROM Kunden ORDER BY Umsatz DESC;
====
SELECT TOP 10 PERCENT Firma FROM Kunden ORDER BY Umsatz DESC;
====
SELECT K.Firma AS Name, K.Ort FROM Kunden AS K WHERE K.Ort Like 'B*' AND K.Umsatz > 100;
====
SELECT Kunden.Firma, Sum(Bestellungen.Betrag) AS Summe FROM Kunden INNER JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr GROUP BY Kunden.Firma HAVING Sum(Bestellungen.Betrag) > 50;
====
SELECT Kunden.Firma, Artikel.Name FROM (Kunden INNER JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr) LEFT JOIN Artikel ON Bestellungen.BestellNr = Artikel.BestellNr;
====
SELECT Kunden.Firma FROM Kunden RIGHT JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr;
====
SELECT Kunden.*, Bestellungen.Betrag FROM Kunden, Bestellungen WHERE Kunden.KundenNr = Bestellungen.KundenNr;
====
PARAMETERS [Welcher Ort] Text ( 255 ), Ab DateTime; SELECT * FROM Kunden WHERE Ort = [Welcher Ort] AND Seit >= Ab;
====
SELECT Firma INTO KundenKopie FROM Kunden WHERE Ort Is Not Null;
====
INSERT INTO Kunden ( Firma, Ort ) SELECT Firma, Ort FROM Kunden WHERE Umsatz > 5;
====
INSERT INTO Kunden ( Firma, Ort ) VALUES ('Neu', 'Berlin');
====
UPDATE Kunden SET Umsatz = Umsatz * 1.1, Ort = 'X' WHERE Ort Is Null;
====
DELETE * FROM Kunden WHERE Umsatz < 0;
====
DELETE Kunden.* FROM Kunden WHERE Umsatz < 0;
====
TRANSFORM Sum(Betrag) AS SummeBetrag SELECT KundenNr FROM Bestellungen GROUP BY KundenNr PIVOT Format(Datum, 'yyyy');
====
TRANSFORM Count(*) AS Anzahl SELECT KundenNr, Sum(Betrag) AS Gesamt FROM Bestellungen GROUP BY KundenNr PIVOT Year(Datum) IN (2024, 2025, 2026);
====
SELECT Ort FROM Kunden UNION SELECT Name FROM Artikel ORDER BY Ort;
====
SELECT Ort FROM Kunden UNION ALL SELECT Name FROM Artikel;
====
SELECT [Firma] & ' (' & [Ort] & ')' AS Anzeige, IIf([Umsatz]>0,'ja','nein') AS Aktiv FROM Kunden WHERE Seit Between #1/1/2020# And #12/31/2026#;
====
SELECT Firma FROM Kunden WHERE KundenNr IN (SELECT KundenNr FROM Bestellungen WHERE Betrag > 10);
====
SELECT Ort, Count(*) AS Anzahl FROM Kunden GROUP BY Ort ORDER BY Count(*) DESC;
====
SELECT q.Firma FROM (SELECT Firma FROM Kunden WHERE Ort = 'Köln') AS q;
====
SELECT Q01.Firma FROM Q01;
====
CREATE TABLE Neu (ID COUNTER, Name TEXT(10));
====
SELECT Kunden.Firma FROM Kunden INNER JOIN Bestellungen ON (Kunden.KundenNr = Bestellungen.KundenNr AND Bestellungen.Betrag > 5);
====
SELECT 1 + 2 AS Drei;
====
SELECT Ort FROM Kunden UNION SELECT Name FROM Artikel UNION ALL SELECT [Mein Feld] FROM [Meine Tabelle];
====
PARAMETERS Mindest Currency; SELECT Ort FROM Kunden WHERE Umsatz > Mindest UNION SELECT Name FROM Artikel;
====
select firma, ort
from kunden
where ort like 'K*'
  and umsatz > 10
order by firma asc;
====
SELECT DISTINCT TOP 3 Firma FROM Kunden ORDER BY Firma;
====
SELECT *, Firma AS [Name mit Leerzeichen] FROM [Meine Tabelle], Kunden;
====
SELECT K.Firma, B.Betrag, A.Name FROM (Kunden AS K INNER JOIN Bestellungen AS B ON K.KundenNr = B.KundenNr) INNER JOIN Artikel AS A ON B.BestellNr = A.BestellNr;
====
INSERT INTO Kunden SELECT * FROM Kunden;
====
UPDATE Kunden INNER JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr SET Kunden.Umsatz = Kunden.Umsatz + Bestellungen.Betrag;
====
DELETE DISTINCTROW Kunden.* FROM Kunden INNER JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr WHERE Bestellungen.Betrag < 0;
====
TRANSFORM Sum(Betrag) AS S SELECT KundenNr FROM Bestellungen WHERE Betrag > 0 GROUP BY KundenNr ORDER BY KundenNr DESC PIVOT Year(Datum);
====
PARAMETERS Jahr Short; TRANSFORM Sum(Betrag) SELECT KundenNr FROM Bestellungen WHERE Year(Datum) = Jahr GROUP BY KundenNr PIVOT Month(Datum);
====
SELECT Firma FROM Kunden WITH OWNERACCESS OPTION;
====
SELECT Firma, Ort FROM Kunden GROUP BY Firma, Ort HAVING Count(*) > 1 ORDER BY Ort, Firma DESC;
====
SELECT Firma FROM Kunden ORDER BY 1;
====
SELECT Kunden.Firma
FROM Kunden
WHERE (((Kunden.Ort)="Köln"));
====
SELECT TOP 5 PERCENT Firma FROM Kunden;
====
SELECT Firma INTO [Neue Tabelle] FROM Kunden;
====
INSERT INTO [Meine Tabelle] ( [Mein Feld] ) SELECT Kunden.Firma AS F FROM Kunden;
====
SELECT [Meine Tabelle].[Mein Feld] FROM [Meine Tabelle] LEFT JOIN Kunden ON [Meine Tabelle].ID = Kunden.KundenNr;
====
SELECT Firma FROM Kunden WHERE Ort = 'O''Hara' AND Firma <> "a;b";
====
SELECT Kunden.Firma, Bestellungen.Betrag FROM Kunden INNER JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr WHERE Bestellungen.Betrag > (SELECT Avg(Betrag) FROM Bestellungen);
====
SELECT Firma FROM Kunden IN 'C:\temp\andere.mdb';
====
DELETE FROM Kunden;
====
SELECT Firma
FROM Kunden ORDER BY Firma;
====
PARAMETERS [Wie heißt] Text ( 50 ); SELECT * FROM Kunden;
====
PARAMETERS a Text; SELECT * FROM Kunden;
====
PARAMETERS a Long, b DateTime, c Bit, d IEEEDouble, e Byte, f Short, g Currency, h IEEESingle, i Binary, j Value; SELECT * FROM Kunden;
====
PARAMETERS a LongText; SELECT * FROM Kunden;
====
PARAMETERS a Guid; SELECT * FROM Kunden;
====
PARAMETERS a LongBinary; SELECT * FROM Kunden;
====
PARAMETERS a Integer, b Double, c Single, d Date, e YesNo, f Money, g Char, h Varchar(20); SELECT * FROM Kunden;
====
SELECT Kunden.Firma FROM (Kunden INNER JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr) INNER JOIN Artikel ON Kunden.KundenNr = Artikel.BestellNr;
====
SELECT Kunden.Firma FROM Kunden INNER JOIN (Bestellungen INNER JOIN Artikel ON Bestellungen.BestellNr = Artikel.BestellNr) ON Kunden.KundenNr = Bestellungen.KundenNr;
====
SELECT Kunden.Firma FROM Kunden INNER JOIN Bestellungen ON (Kunden.KundenNr = Bestellungen.KundenNr) AND (Kunden.Umsatz = Bestellungen.Betrag);
====
SELECT Kunden.Firma FROM ((Kunden INNER JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr) INNER JOIN Artikel ON Bestellungen.BestellNr = Artikel.BestellNr) LEFT JOIN [Meine Tabelle] ON Artikel.ArtikelNr = [Meine Tabelle].ID;
====
SELECT q.Firma, Bestellungen.Betrag FROM (SELECT KundenNr, Firma FROM Kunden) AS q INNER JOIN Bestellungen ON q.KundenNr = Bestellungen.KundenNr;
====
SELECT Kunden.Firma, Artikel.Name FROM Kunden, Bestellungen INNER JOIN Artikel ON Bestellungen.BestellNr = Artikel.BestellNr;
====
SELECT Firma
FROM Kunden
UNION
SELECT Name
FROM Artikel
ORDER BY Firma;
====
SELECT Firma FROM Kunden UNION ALL SELECT Name FROM Artikel UNION SELECT Ort FROM Kunden;
====
(SELECT Firma FROM Kunden) UNION (SELECT Name FROM Artikel);
====
UPDATE [Meine Tabelle] SET [Meine Tabelle].[Mein Feld] = 'x', [Mein Feld] = 'y';
====
INSERT INTO Kunden ( Firma ) VALUES ("a");
====
SELECT Firma, Count(*) AS N FROM Kunden GROUP BY Firma WITH OWNERACCESS OPTION;
====
SELECT TOP 1 * FROM Kunden ORDER BY KundenNr DESC;
====
SELECT DISTINCT *
FROM Kunden;
====
SELECT Kunden.Firma FROM Kunden INNER JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr AND Kunden.Umsatz = Bestellungen.Betrag;
====
SELECT Kunden.Firma FROM Kunden INNER JOIN Bestellungen ON ((Kunden.KundenNr = Bestellungen.KundenNr) AND (Kunden.Umsatz = Bestellungen.Betrag));
====
SELECT Kunden.Firma FROM Kunden INNER JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr OR Kunden.Umsatz = Bestellungen.Betrag;
====
SELECT Kunden.Firma FROM Kunden INNER JOIN Bestellungen ON (Kunden.KundenNr = Bestellungen.KundenNr) OR (Kunden.Umsatz = Bestellungen.Betrag);
====
SELECT Kunden.Firma FROM Kunden INNER JOIN Bestellungen ON Bestellungen.KundenNr = Kunden.KundenNr;
====
SELECT Kunden.Firma FROM Kunden INNER JOIN Bestellungen ON Kunden.KundenNr > Bestellungen.KundenNr;
====
SELECT Kunden.Firma FROM Kunden LEFT JOIN Bestellungen ON (Kunden.KundenNr = Bestellungen.KundenNr) AND (Kunden.Umsatz = Bestellungen.Betrag) AND (Kunden.Seit = Bestellungen.Datum);
====
SELECT Kunden.Firma FROM (Kunden INNER JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr) INNER JOIN Artikel ON (Bestellungen.BestellNr = Artikel.BestellNr) AND (Kunden.KundenNr = Artikel.ArtikelNr);
====
SELECT Kunden.Firma FROM Kunden INNER JOIN Bestellungen ON Kunden.KundenNr=Bestellungen.KundenNr;
====
SELECT Kunden.Firma FROM Kunden INNER JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr WHERE (Kunden.Ort = 'A') AND (Kunden.Firma = 'B');
====
SELECT Kunden.Firma FROM Kunden AS Kunden INNER JOIN Bestellungen AS B2 ON Kunden.KundenNr = B2.KundenNr;
====
INSERT INTO Kunden SELECT Firma FROM Kunden;
====
INSERT INTO Kunden SELECT Kunden.Firma AS Ort FROM Kunden;
====
INSERT INTO Kunden VALUES (1, 'a', 'b', 2, #1/1/2020#);
====
UPDATE DISTINCTROW Kunden SET Ort = 'x';
====
SELECT Firma FROM Kunden K WHERE K.Ort = 'x';
====
SELECT Firma FROM Kunden WHERE Ort = 'a' ORDER BY Firma DESC , Ort ASC;
====
SELECT Kunden!Firma FROM Kunden;
====
SELECT ALL Firma FROM Kunden;
====
CREATE TABLE Neu2 (ID COUNTER, Name TEXT(10))
====
SELECT Firma FROM [SELECT Firma FROM Kunden]. AS x;
====
SELECT Firma AS F, Ort AS O FROM Kunden ORDER BY Firma
