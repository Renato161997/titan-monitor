<p align="center"><img src="assets/logo.png" width="96" alt=""></p>
<h1 align="center">Titan Monitor</h1>

Monitor per Windows del Corsair iCUE LINK TITAN 360: liquido, pompa e ventole dal System Hub,
più CPU, GPU, memoria e dischi. Non manda mai comandi che cambiano pompa o ventole.

## Installazione

1. Scarica `TitanMon-x.y.z.zip` dall'ultima [release](https://github.com/Renato161997/titan-monitor/releases/latest) ed estrailo.
2. Doppio clic su **Installa.cmd** e conferma la richiesta di Windows.

L'app parte all'accesso, nell'area di notifica, e si aggiorna da sola.
Si disinstalla da **App installate** o con `Disinstalla.cmd`.

Serve il driver [PawnIO](https://pawnio.eu) (installato da `Installa.cmd`) per temperatura,
frequenza e potenza della CPU e per le ventole della scheda madre.

## Sviluppo

- `src/TitanMon`: app (.NET Framework 4.8, WinForms + WebView2) e interfaccia in `ui/`.
- `installer`: installazione, disinstallazione e `update.ps1`, che installa una release verificata
  e torna alla versione precedente se la nuova non produce letture entro 90 secondi.
- `tools/package.ps1 -Version x.y.z`: build e pacchetto in `dist/`.
- `tools/preview/render.py`: schermate dell'interfaccia con dati di esempio.

Una release si pubblica da **Actions → release → Run workflow** con il numero di versione
(o con un tag `vX.Y.Z`): compila, prova l'eseguibile, crea il tag e allega zip e SHA-256.
Le app installate la trovano entro 6 ore. Le novità vanno in `CHANGELOG.md`.

## Licenza

Software proprietario, tutti i diritti riservati: il codice è visibile ma non può essere
copiato, modificato o ridistribuito. Le release ufficiali si possono scaricare e usare
gratuitamente per uso personale. Dettagli in [LICENSE](LICENSE); i componenti di terze parti
hanno le proprie licenze ([THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)).
