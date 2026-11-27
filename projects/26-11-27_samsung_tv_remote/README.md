# Samsung-TV finden und fernsteuern

Kleines C#-Konsolenprogramm (.NET 6 oder neuer), das einen Samsung-Smart-TV (Tizen, ca. ab Baujahr 2016)
im Heimnetz findet und ihn vom PC aus steuert.

## Voraussetzungen

- .NET SDK 6 oder neuer: https://dotnet.microsoft.com/download
- PC und TV im selben Netz, TV eingeschaltet
- Am TV: Einstellungen → Allgemein → Externe Geräteverwaltung → Geräteverbindungs-Manager → Zugriff erlauben

## Starten

```
cd projects/26-11-27_samsung_tv_remote
dotnet run
```

Das Programm sucht den TV (erst per SSDP, sonst durch Abfragen des lokalen Netzes auf Port 8001).
Beim ersten Verbinden erscheint am TV die Frage „PC-Fernbedienung zulassen?“ → **Zulassen**.
Danach wird ein Token in `tokens.json` gespeichert, damit die Frage nicht wieder kommt.

Direkt mit bekannter IP oder einzelne Tasten senden:

```
dotnet run -- --ip 192.168.178.50
dotnet run -- --ip 192.168.178.50 KEY_VOLUP KEY_VOLUP
```

## Befehle im Menü

| Befehl | Wirkung |
|---|---|
| `laut`, `leise`, `stumm` | Lautstärke |
| `hoch`, `runter`, `links`, `rechts`, `ok`, `zurück`, `home`, `menü` | Navigation |
| `kanal+`, `kanal-`, `23` | Sender |
| `quelle`, `hdmi` | Eingang |
| `aus` | Ausschalten |
| `apps` / `app <AppId>` | Apps auflisten / starten |
| `text <Text>` | Text in Eingabefeld tippen |
| `KEY_...` | Beliebige Samsung-Taste (z. B. `KEY_PLAY`) |
| `info` | Geräteinformationen |

## Grenzen

- Ältere Samsung-TVs (vor 2016, Port 55000) werden nicht unterstützt.
- Einschalten aus dem Standby geht so nicht (dafür bräuchte es Wake-on-LAN).
- Bild-/Toneinstellungen lassen sich nur über Tastenfolgen im Menü ändern, nicht direkt setzen.
