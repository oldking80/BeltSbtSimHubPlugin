# Cinghie SBT per SimHub

Plugin autonomo per MAIRA SBT basato sul [sorgente MIT di Marvin Herbold](https://github.com/mherbold/MairaSbtSimHubPlugin). Usa la telemetria di SimHub; non richiede l'app MAIRA. La solution e la DLL hanno nomi distinti dal plugin originale. La licenza e l'avviso di copyright sono conservati in [LICENSE](LICENSE).

## Guida utente

### Installazione e primo collegamento

1. Installa SimHub su Windows e chiudilo. Il dispositivo deve usare il firmware MAIRA SBT compatibile con il riconoscimento `WHAT ARE YOU?` → `MAIRA SBT`.
2. Se parti dal sorgente GitHub, compila la solution come indicato in [Requisiti e build](#requisiti-e-build): `artifacts/` è una cartella generata e non è inclusa nel repository. Se hai ricevuto una DLL già compilata, usa quella.
3. Copia **solo** `BeltSbtSimHubPlugin.dll` dalla cartella `artifacts/CinghieSbtSimHubPlugin/` (oppure dalla distribuzione ricevuta) nella cartella principale di SimHub, normalmente `C:\Program Files (x86)\SimHub\`. Il file `.pdb` non serve. Se hai anche il plugin MAIRA originale, conservalo come backup e disattivalo o sposta la sua DLL fuori dalla cartella di caricamento: i due plugin non devono aprire insieme la stessa COM.
4. Avvia SimHub e apri **Cinghie SBT**. Collega l'Arduino Nano e verifica **Dispositivo connesso** e la porta COM. Con **Avvio automatico** attivo, il plugin ricerca il dispositivo anche se lo colleghi dopo l'avvio di SimHub.
5. Se la connessione non parte, premi **Connetti** per forzare subito una ricerca. **Disconnetti** interrompe la connessione e sospende la riconnessione automatica fino a una nuova pressione di **Connetti** o al prossimo avvio.

Per installarlo su un altro PC basta la DLL, purché vi sia SimHub con il supporto .NET Framework 4.8. Le impostazioni non sono incorporate nella DLL: per trasferire i profili, con SimHub chiuso copia anche `PluginsData/Common/BeltSbtPlugin.BeltSbtUserProfiles.json` dalla cartella SimHub del vecchio PC. Salva prima una copia del file eventualmente presente sul PC di destinazione.

Se distribuisci una copia del plugin, includi il file [LICENSE](LICENSE) con la DLL o con il sorgente: il codice di partenza è concesso sotto licenza MIT e il suo avviso di copyright deve restare presente.

### Profili utente

Il menu **Profilo attivo** seleziona l'intera configurazione: connessione, calibrazione, effetti, scelta Auto Max G e valori appresi. Per partire da una configurazione esistente, inserisci **Nuovo nome**, scegli **Copia da** e premi **Crea profilo**. **Importa nel profilo attivo** sostituisce le impostazioni del profilo corrente con quelle del profilo sorgente. **Elimina profilo** rimuove quello attivo; l'ultimo profilo non può essere eliminato.

### Calibrazione delle cinture

Imposta **Allentata / minimo**, **Riposo / neutro** e **Tesa / massimo** con slider o campo numerico. I tre valori sono indipendenti, ma devono rispettare l'ordine minimo ≤ neutro ≤ massimo. Puoi modificarli anche durante la guida: la calibrazione viene salvata e i servi continuano a seguire la telemetria. **Applica angoli** reinvia i valori al dispositivo. **Velocità max** limita la velocità dei servi; dopo averla modificata premi **Applica velocità**.

Per vedere una posizione precisa fuori dalla guida, premi **Seleziona minimo**, **Seleziona neutro** o **Seleziona massimo**: il riquadro si evidenzia, entrambi i servi raggiungono quell'angolo e seguono lo slider. Premi di nuovo lo stesso pulsante per terminare la selezione. Prima di fare prove di movimento, lascia le cinture libere e verifica che gli angoli scelti siano adatti al tuo montaggio.

**Prova un servo alla volta** permette di scegliere un **Angolo di prova** e muovere il solo canale sinistro o destro; l'altro resta al minimo. Premi **Ferma prova** per restituire il controllo alla telemetria. **Scambia servo sinistro e destro** scambia i comandi dei due canali senza invertire il verso di rotazione. **Montaggio capovolto (firmware)** è un'impostazione separata per il montaggio fisico capovolto.

![Schermata del plugin: profili utente, connessione e calibrazione delle cinture](docs/images/pannello-calibrazione.png)

*Profili, stato COM, angoli globali e prova individuale dei servi.*

### Encoder della button box

In **SimHub → Controlli ed eventi** associa i tre input Joystick dell'encoder alle azioni `EncoderIncreaseSelectedCalibrationValue` (destra), `EncoderDecreaseSelectedCalibrationValue` (sinistra) e `EncoderNextCalibrationParameter` (pressione). Ogni scatto cambia di **1°** il parametro selezionato. La pressione segue **Nessuno → Minimo → Neutro → Massimo → Nessuno**. L'indicatore **Calibrazione** mostra la selezione corrente; **Feedback audio dell'encoder** attiva o disattiva i suoni di conferma. Non serve modificare il firmware della button box o del belt.

### Profilo vettura e Max G

Durante il gioco la pagina mostra **Classe AMS2 rilevata**, **Vettura rilevata**, categoria e profilo applicato. **Categoria manuale** forza una categoria quando il riconoscimento automatico non è quello desiderato. Apri **Modifica Max G predefiniti, categoria e classe** per impostare i tre limiti manuali; un campo di categoria o classe lasciato vuoto eredita il valore del livello superiore.

Con **Regola automaticamente Max G dai dati filtrati** attivo, scegli una delle due modalità:

| Modalità | Come usarla |
| --- | --- |
| **Continuo (attuale)** | Aggiorna durante la guida i Max G della classe. I valori possono sia salire sia scendere. È la scelta predefinita per i profili esistenti. |
| **Stabile per vettura** | Usa i Max G della classe durante l'apprendimento. Dopo almeno 1200 campioni validi e tre stime stabili, fissa Surge, Sway e Heave per il modello rilevato e li riusa nelle sessioni successive. Premi **Ricalcola Max G di questa vettura** per cancellare solo quei valori e ricominciare. |

Il filtro scarta picchi oltre ±8 G, salti bruschi e campioni sotto 30 km/h nella modalità per vettura. Riduce l'effetto di urti brevi, ma non può riconoscere con certezza ogni collisione o uscita di pista prolungata. La pagina confronta i Max G della classe e quelli fissi della vettura. Se SimHub non fornisce il nome della vettura, resta in uso la scala della classe.

### Effetti e risposta live

Le schede **Surge**, **Sway** e **Heave** hanno ciascuna un interruttore **Attivo**. I diagrammi descrivono il segno normalizzato usato dal plugin; **Inverti effetto** scambia la risposta positiva e negativa.

| Effetto | Risposta mostrata nella pagina |
| --- | --- |
| **Surge** | Accelerazione longitudinale: un valore normalizzato positivo tende entrambe le cinture, uno negativo le rilascia. |
| **Sway** | Accelerazione laterale: un valore normalizzato positivo tende la destra e rilascia la sinistra; uno negativo fa il contrario. **Solo tensione** lascia al neutro la cintura che altrimenti si allenterebbe. |
| **Heave** | Accelerazione verticale: un valore normalizzato positivo tende entrambe le cinture. L'inversione è attiva per impostazione predefinita. |

Apri **Dettagli avanzati** per regolare **Zona morta** (ignora i segnali piccoli), **Smussamento** (riduce le variazioni rapide ma aggiunge ritardo) e **Curva**. Curva `0` è lineare; valori negativi rendono più percepibili i segnali piccoli, valori positivi privilegiano quelli forti. **Max G applicato** è la scala usata in quel momento: un valore più basso rende l'effetto più sensibile. Parti da modifiche piccole e confronta la **Risposta live** mentre guidi.

**Risposta live** mostra G correnti, angolo richiesto alle due cinture e picchi G grezzi. Questi picchi includono anche gli urti: **Azzera intervalli G osservati** azzera la visualizzazione degli intervalli, non i Max G già salvati. Se compare **In attesa di dati di gioco**, la telemetria non sta alimentando gli effetti in quel momento. **Usa telemetria dei replay** permette di riprodurre gli effetti anche durante i replay; per impostazione predefinita è disattivata.

### ABS e bloccaggio delle ruote anteriori

**Vibrazione ABS** usa il segnale ABS fornito da SimHub e agisce su entrambe le cinture. **Vibrazione bloccaggio ruote anteriori** usa i segnali delle due ruote anteriori durante la frenata e vibra il lato interessato; l'ABS ha priorità se i due eventi coincidono. Le frequenze e ampiezze sono impostabili separatamente.

Se non senti vibrazione, con il belt connesso e i dati di gioco inattivi premi **Prova ABS (entrambi)**, **Prova blocco sinistro** o **Prova blocco destro**. La prova dura 3 secondi a 3 Hz con l'ampiezza impostata. Se la prova funziona ma durante la guida il conteggio delle attivazioni resta a zero, controlla i segnali ABS e bloccaggio mostrati dalla pagina. Se il conteggio aumenta ma la vibrazione è debole, prova una frequenza più bassa tenendo conto della velocità massima dei servi.

![Schermata del plugin: profilo vettura, effetti, risposta live e vibrazioni](docs/images/pannello-effetti.png)

*Max G, diagrammi degli effetti, telemetria e prove di vibrazione.*

## Requisiti e build

- SimHub 9.x con gli assembly `GameReaderCommon.dll`, `SimHub.Plugins.dll`, `SimHub.Logging.dll`, `WoteverCommon.dll` e `log4net.dll`.
- Visual Studio 2022 con workload **Sviluppo desktop .NET** e targeting pack **.NET Framework 4.8**. Il progetto originale dichiara `v4.8`; questa solution usa `net48` e WPF.
- Variabile d'ambiente `SIMHUB_INSTALL_PATH` impostata alla cartella di SimHub, ad esempio `C:\Program Files (x86)\SimHub\`. In alternativa: `dotnet build BeltSbtSimHubPlugin.sln -c Release -p:SIMHUB_INSTALL_PATH="C:\Program Files (x86)\SimHub"`.

Da PowerShell:

```powershell
dotnet restore BeltSbtSimHubPlugin.sln
dotnet build BeltSbtSimHubPlugin.sln -c Release --no-restore
```

La DLL risultante è `artifacts/CinghieSbtSimHubPlugin/BeltSbtSimHubPlugin.dll`. Nessun evento post build la copia nella cartella SimHub.

## Profili utente

La sezione **Profilo utente** è in cima alla pagina. Al primo avvio della versione con profili, le impostazioni esistenti diventano il profilo **Predefinito**. Ogni profilo salva l'intera configurazione: connessione e replay, calibrazione, montaggio e scambio dei servi, effetti e override AMS2. Il profilo attivo viene ricordato al riavvio.

Per crearne uno, scrivi un nome, scegli **Copia da** e premi **Crea profilo**: il nuovo profilo viene subito attivato. **Importa nel profilo attivo** sostituisce tutte le sue impostazioni con una copia della sorgente. **Elimina profilo** rimuove quello attivo e passa a un altro; l'ultimo profilo non può essere eliminato. Il cambio di profilo interrompe le prove manuali e riapplica al dispositivo calibrazione, velocità e montaggio del profilo scelto. I profili sono persistiti da SimHub sotto `BeltSbtUserProfiles`; il precedente `BeltSbtPluginSettings` resta come copia di compatibilità del profilo attivo.

## Installazione e ripristino

1. Chiudere SimHub. Conservare `MairaSbtSimHubPlugin.dll` e le sue impostazioni. Per impedire che due plugin aprano la stessa porta COM, spostare **solo** la DLL originale fuori dalla cartella di caricamento di SimHub, per esempio in una cartella di backup. Non cancellarla né sovrascriverla.
2. Copiare `BeltSbtSimHubPlugin.dll` nella cartella principale di SimHub e riavviare SimHub. Aprire **Cinghie SBT**. Collegare l'hardware e controllare lo stato e la porta COM. Provare il movimento con le cinture libere, poi verificare i tre assi in AMS2.
3. Per tornare al plugin originale, chiudere SimHub, rimuovere `BeltSbtSimHubPlugin.dll` dalla cartella SimHub, rimettere `MairaSbtSimHubPlugin.dll` nella posizione iniziale e riavviare. Le impostazioni restano separate: `BeltSbtPluginSettings` e `SbtPluginSettings`.

Con **Avvio automatico** attivo, il plugin riprova la ricerca del belt ogni 4 secondi anche se viene collegato dopo l'avvio di SimHub. Dopo una disconnessione USB inattesa cerca di nuovo la porta, anche se il numero COM cambia. **Disconnetti** sospende invece la riconnessione automatica fino a **Connetti** o al prossimo avvio di SimHub. Disattivare **Plugin attivo** ferma e attende il worker di connessione.

Nella calibrazione, scegli Minimo, Neutro o Massimo tramite encoder o pagina anche durante la guida. Tutti gli slider e i campi numerici sono sempre modificabili; la selezione evidenzia il parametro usato per l'anteprima dei servi fuori dalla guida. Il minimo si ferma al neutro, il neutro resta fra minimo e massimo e il massimo non scende sotto il neutro. Le modifiche vengono salvate e accodate al firmware; **Applica angoli** forza nuovamente l'invio. Durante la guida live i servi continuano a seguire la telemetria; fuori dalla guida o in replay seguono l'angolo selezionato anche dopo aver rilasciato lo slider.

**Prova un servo alla volta:** scegli l'angolo con lo slider e premi **Prova canale sinistro** o **Prova canale destro**. Il canale selezionato segue lo slider; l'altro riceve il minimo. La pagina mostra quale servo fisico riceve ciascun canale. **Ferma prova** riporta entrambi al minimo e restituisce il controllo alla telemetria. La prova funziona anche senza dati di gioco, purché il dispositivo sia connesso, e termina quando si chiude la pagina o si perde la connessione.

**Scambia servo sinistro e destro** inverte i due bersagli nei comandi `S` inviati dal plugin, senza riflettere gli angoli né cambiare i collegamenti. La prova individuale usa lo stesso percorso dei comandi di gioco: attivando lo scambio durante **Prova canale sinistro**, il movimento passa all'altro servo fisico. **Montaggio capovolto (firmware)** conserva separatamente la funzione preesistente `IL`: il firmware scambia i canali e adatta anche la propria inversione interna per il montaggio capovolto. Lo scambio software vale soltanto per i comandi prodotti dal plugin; il firmware torna autonomamente ai propri minimi dopo 1000 ms senza comandi `S`.

Lo slider della prova servo mantiene il proprio angolo quando cambiano minimo, neutro o massimo. Il comando effettivo resta limitato tra minimo e massimo.

## Calibrazione con encoder della button box

Il plugin espone tre azioni a impulso con `AddAction` del Plugin SDK SimHub:

- `EncoderIncreaseSelectedCalibrationValue` — rotazione a destra, +1° al parametro selezionato.
- `EncoderDecreaseSelectedCalibrationValue` — rotazione a sinistra, −1° al parametro selezionato.
- `EncoderNextCalibrationParameter` — pressione, passa al parametro successivo. La vecchia azione `EncoderToggleNeutralMaximum` resta disponibile come alias per le associazioni già salvate.

In **SimHub → Controlli ed eventi**, associa i tre pulsanti Joystick della button box alle tre azioni. L'associazione esistente del pulsante a `EncoderToggleNeutralMaximum` può restare. Ogni pressione produce un solo evento, anche se si tiene premuto; la pressione lunga non avvia più la prova movimento.

All'avvio e dopo un cambio di profilo non è selezionato alcun parametro. Ogni pressione percorre **Nessuno → Minimo → Neutro → Massimo → Nessuno**. Si può selezionare un parametro anche dalla pagina del plugin; premendo nuovamente il parametro già selezionato si torna a Nessuno. La scheda selezionata è evidenziata; tutti gli slider e i campi numerici restano modificabili. L'encoder può modificare soltanto il parametro selezionato, rispettando **0–90° per Minimo**, **Minimo–Massimo per Neutro** e **90–180° per Massimo**.

La selezione e la modifica sono disponibili sempre. Fuori dalla guida e nei replay, se il dispositivo è connesso, entrambi i servi raggiungono l'angolo selezionato e seguono ogni modifica dello slider, del campo o dell'encoder. La posizione resta comandata anche dopo aver rilasciato lo slider. In guida live la selezione resta visibile e modificabile, ma la posizione dei servi continua a dipendere dalla telemetria. La selezione non viene salvata; i valori degli angoli restano nel profilo utente. Non occorre modificare il firmware.

**Feedback audio dell'encoder** si può disattivare per profilo. L'audio usa l'uscita predefinita di Windows: note diverse confermano Nessuno, Minimo, Neutro e Massimo; due note ascendenti o discendenti confermano la modifica dell'angolo. Ai limiti, quando il valore non cambia, non suona.
## Protocollo e calcoli

La [versione pubblica di SBT.ino](https://github.com/mherbold/MarvinsAIRARefactored/blob/main/InnoSetup/SBT/SBT.ino) conferma 115200 baud, 8N1, handshake `WHAT ARE YOU?` → `MAIRA SBT`, posizioni in decimi di grado e comandi `SL`, `NL`, `AL`, `BL`, `ML`, `IL`, `EL`. Il firmware torna al minimo se non riceve un comando `S` valido per 1000 ms; il plugin invia un keep alive entro 500 ms. La velocità `ML` è in decimi di grado al secondo. La versione pubblica del firmware accetta 5–500 °/s; il plugin di partenza limita l'impostazione a 5–240 °/s e mantiene tale limite.

Il calcolo proviene da `MairaSbtPlugin.cs` e `SbtMath.cs` originali: media di tre frame; accelerazioni divise per 9,80665 m/s²; normalizzazione con Max G; dead zone, curva, inversione e smoothing; `Left = SoftLimiter(Surge + Heave - Sway)`, `Right = SoftLimiter(Surge + Heave + Sway)`; mappatura a tratti fra minimo, neutro e massimo. L'ABS attivo invia la vibrazione `EL` su entrambi i lati. Il valore Heave ha inversione attiva per default.

**Discrepanze nel README originale:** descrive Surge con un segno meno e Heave con sottrazione della gravità, ma il codice effettivo usa `AccelerationSurge / G` e `AccelerationHeave / G`, poi applica l'eventuale inversione. Descrive anche velocità predefinita 25 °/s, mentre il modello delle impostazioni usa 180 °/s. I diagrammi della nuova UI descrivono il segno *normalizzato* e il comportamento con i default del codice.

## Profili AMS2

Il plugin legge il campo `CarClass` dalla struttura `GameData.NewData` di SimHub e, se vuoto, prova la proprietà `DataCorePlugin.GameData.CarClass`. Il valore grezzo è mostrato nella pagina. Le classi riconosciute sono classificate per pattern del nome ricevuto: GT1/GT2/GTE/GT3/GT4 → GT; LMP1/LMP2/LMP3/LMDh/LMPH → Prototipo; nomi con `Formula` → Formula; nomi con `Touring`, `Turismo` o `Stock Car` → Turismo. Nomi sconosciuti o assenti usano **Predefinito**. Non viene creata una lista di classi AMS2 supposte: l'override della classe è associato esattamente al nome normalizzato rilevato durante la guida. La categoria può essere scelta manualmente.

Ogni classe eredita i tre Max G della categoria; ogni categoria eredita da Predefinito. Un campo vuoto significa “eredita” e un valore digitato crea l'override esplicito. Soltanto Surge/Sway/Heave Max G sono profilati. Calibrazione, velocità e inversione bracci sono globali. Le impostazioni sono salvate con il meccanismo `ReadCommonSettings`/`SaveCommonSettings` di SimHub.

**Risposta live** mostra i picchi grezzi in G per ciascun asse, inclusi gli urti, riferiti alla classe/categoria attiva dall'ultimo azzeramento. Con **Regola automaticamente Max G dai dati filtrati** attivo, il plugin esclude dall'apprendimento i campioni oltre 8 G su uno degli assi. Dopo almeno 300 campioni validi (circa 15 secondi a 20 Hz), calcola ogni secondo il 5° e il 95° percentile degli ultimi 600 campioni: brevi collisioni e picchi isolati non determinano più il limite. I tre Max G si avvicinano gradualmente al 120% dei rispettivi picchi filtrati. L'Heave richiede anche una variazione filtrata di almeno 0,25 G per evitare di usare la sola componente costante. I limiti inferiori sono 0,5 G per Surge/Sway e 1,5 G per Heave. La pagina mostra separatamente i picchi filtrati usati dall'Auto Max G. Gli aggiornamenti sono salvati nel profilo utente e, quando la classe è riconosciuta, nel suo override AMS2; disattivando l'opzione i valori appresi restano modificabili a mano. **Azzera intervalli G osservati** riavvia la raccolta senza cancellare i Max G già appresi.

### Scelta del comportamento Auto Max G

Con **Regola automaticamente Max G** attivo, scegli **Continuo (attuale)** oppure **Stabile per vettura**. I profili esistenti mantengono **Continuo**. Questa modalità continua a modificare i limiti della categoria/classe verso l'alto e verso il basso; passando a **Stabile per vettura**, quei limiti restano disponibili come riferimento e come scala provvisoria durante l'apprendimento. La pagina mostra i valori delle due modalità e i Max G effettivamente applicati agli effetti.

**Stabile per vettura** usa `CarModel` fornito da SimHub per associare i valori al modello rilevato. Se il nome manca, applica i limiti della classe e non salva una calibrazione anonima. Per una vettura nuova raccoglie almeno 1200 campioni di guida sopra 30 km/h, scartando valori non finiti, oltre ±8 G e salti improvvisi oltre 2,5 G con una breve pausa dopo il salto. Calcola il 5° e il 95° percentile degli ultimi 1200 campioni, richiede variazione sufficiente su tutti e tre gli assi e tre stime consecutive entro l'8% circa. Applica un margine del 20% e gli stessi minimi della modalità continua. Quando la stima è stabile, salva i tre valori nel profilo utente **una sola volta** per quel modello: non scendono né salgono durante il resto della sessione e vengono riutilizzati ai successivi avvii. **Ricalcola Max G di questa vettura** cancella solo quella calibrazione e riparte dalla scala della classe. Il filtro riduce l'influenza di urti brevi; senza un segnale affidabile di collisione o uscita di pista non può garantire di escludere eventi anomali prolungati.

## Vibrazione per bloccaggio anteriore

**Vibrazione bloccaggio ruote anteriori** è indipendente dall'ABS e inizialmente disattivata in ogni profilo esistente. Usa i valori `FeedbackData.FrontLeftWheelLock` e `FrontRightWheelLock` forniti da SimHub: se il freno è premuto, la velocità è almeno 10 km/h e il valore di bloccaggio supera 0,05, invia la vibrazione `EL` soltanto sul lato interessato. Frequenza (1–15 Hz) e ampiezza (0–60°) si regolano con slider e sono salvate nel profilo utente. Se ABS e bloccaggio sono simultanei, prevale la vibrazione ABS già presente. Il plugin non calcola il bloccaggio dalla sola pressione del freno; quando SimHub non fornisce `FeedbackData`, l'effetto resta spento. La pagina mostra valori ricevuti, freno, velocità e conteggi delle attivazioni ABS e bloccaggio. Ogni impulso rilevato mantiene il comando di vibrazione per almeno 250 ms, così un segnale breve può produrre un movimento percepibile.

Per separare problemi di telemetria e movimento, con dispositivo connesso e dati di gioco inattivi premi **Prova ABS (entrambi)**, **Prova blocco sinistro** o **Prova blocco destro**. La prova dura 3 secondi, usa il comando `E` originale, porta i servi al neutro e vibra a 3 Hz con l'ampiezza impostata. Termina automaticamente e riporta i servi al minimo; una sessione di gioco che inizia la interrompe. Se la prova si sente ma i conteggi restano a zero durante una frenata, controlla i segnali forniti da SimHub/AMS2. Se il conteggio aumenta e il pannello mostra «vibrazione richiesta» ma non si sente, prova una frequenza più bassa: con velocità massima dei servi a 200°/s, 10 Hz può limitare fortemente l'escursione meccanica.

## Limiti di verifica

Lo screenshot dell'interfaccia corrente e il mockup sono stati ricevuti: il primo è servito come contesto SimHub, il secondo per la gerarchia visiva della nuova pagina. I valori e le direzioni degli effetti provengono invece dal codice. La copia locale allegata di `SBT.ino` non era disponibile; il firmware è stato verificato nella versione pubblica collegata sopra, senza poterla confrontare con quella montata sul dispositivo. La build è stata eseguita contro gli assembly di SimHub installati localmente. I nomi delle classi effettivamente emessi da AMS2 e il movimento dei servi richiedono una sessione di gioco e l'hardware collegato, non disponibili durante la build.
