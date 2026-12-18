# NetPublisher

## Sinossi
NetPublisher è un'applicazione desktop per .NET che centralizza la gestione della pubblicazione dei progetti in un unico flusso di lavoro. Basato su .NET Framework 4.8 con interfaccia utente WPF, viene eseguito come eseguibile a 64 bit e impone una singola istanza in esecuzione tramite un mutex denominato. Codice prodotto: NETPUBLISHER.

## Scopo
La soluzione aiuta team e sviluppatori individuali a organizzare, rivedere e consegnare artefatti di pubblicazione senza passare tra strumenti disconnessi. Combina navigazione dei repository, trasferimento file, pulizia e gestione delle preferenze all'interno di un'unica finestra brandizzata.

## Funzioni principali
- Gestione della pubblicazione dei progetti tramite un flusso unificato.
- Navigazione e selezione dei repository GitHub.
- Esplorazione FTP e operazioni sui file tramite un controllo esploratore dedicato.
- Rilevamento e rimozione di risorse di pubblicazione orfane.
- Preferenze utente, inclusa la configurazione del servizio AI.
- Persistenza di profili, preferenze e connessioni.
- Controllo aggiornamenti automatico collegato al codice prodotto NETPUBLISHER.
- Esecuzione a singola istanza con schermata di avvio all'avvio.
- Interfaccia WPF tematizzata con tipografia Segoe UI e controlli adattivi.

## Flussi operativi
1. Avvio: l'applicazione avvia una schermata di avvio, verifica che non sia in esecuzione un'altra istanza e apre la finestra principale.
2. Finestra principale: l'utente accede a profili di pubblicazione, connessioni e azioni del flusso di lavoro dalla shell centrale.
3. Flusso GitHub: apri la finestra dei repository, elenca i repository disponibili e seleziona il target per la pubblicazione.
4. Flusso FTP: apri l'esploratore FTP, naviga tra le directory remote e gestisci i file tramite la barra di stato delle operazioni.
5. Flusso di pulizia: apri la finestra degli orfani, esamina le risorse non referenziate e rimuovile.
6. Flusso preferenze: configura il servizio AI e altre impostazioni dell'applicazione tramite la finestra di dialogo delle preferenze.
7. Uscita: le risorse vengono rilasciate e il mutex viene chiuso.

## Moduli
- Finestra principale: shell principale con barra del titolo, accento del brand e navigazione.
- Finestra repository GitHub: elenco e selezione dei repository.
- Finestra e controllo esploratore FTP: navigazione file remoti e stato del trasferimento.
- Finestra pulizia orfani: identificazione ed eliminazione degli elementi orfani.
- Finestra preferenze: schede impostazioni, incluse le opzioni del servizio AI.
- Servizi in background: orchestrazione del flusso di lavoro, archivio profili, archivio preferenze, archivio connessioni e controllo aggiornamenti.

## Pubblicazione
NetPublisher supporta la pubblicazione su repository GitHub ed endpoint FTP. Gli artefatti di pubblicazione sono coordinati tramite il servizio di flusso di lavoro e tracciati dagli archivi profili e connessioni. Il documento non include endpoint o credenziali specifici.

## Vantaggi commerciali
- Punto di controllo unico per le consegne dei progetti, con riduzione della frammentazione degli strumenti.
- Supporto per entrambi i canali di distribuzione GitHub e FTP in un'unica licenza.
- La pulizia automatica degli orfani riduce gli sprechi di archiviazione e il rischio di distribuzione.
- Le preferenze centralizzate semplificano l'onboarding e la standardizzazione tra gli utenti.
- Il meccanismo di aggiornamento mantiene il prodotto aggiornato senza intervento manuale.
- Esperienza desktop professionale ottimizzata per ambienti Windows a 64 bit.
