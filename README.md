# M2 — Classificazione dei ticket ERP

## Cosa fa il progetto

Questo progetto aiuta a fare una prima valutazione dei ticket di assistenza di un ERP, il software con cui un’azienda gestisce attività come fatture, ordini e magazzino. A partire dal testo di una richiesta, propone **l’area interessata**, **la priorità** e **se serve una revisione umana**.

> **Esempio.** «La fattura elettronica è bloccata e devo inviarla oggi.» Il sistema può proporre **Fatturazione**, con priorità **Alta**, e chiedere a un operatore di verificare il caso.

Il modello di intelligenza artificiale gira sul computer tramite Ollama. Prima di interpellarlo, il programma cerca nel ticket istruzioni sospette, per esempio frasi che tentano di imporre una risposta. Se trova un segnale o il controllo resta incompleto, per impostazione predefinita passa il caso alla revisione manuale. Negli altri casi controlla la risposta ricevuta e può indicare il ticket come candidato all’instradamento.

È un laboratorio dimostrativo. La prova si ferma alla decisione mostrata a schermo.

## Come funziona


Laboratorio .NET 10. `TicketClassifier` invia istruzioni e testo del ticket separatamente attraverso `ILlmClient`, poi passa il testo restituito a `TicketClassificationParser`.

Il parser accetta solo tre proprietà JSON distinte, `category`, `priority` e `requiresHumanReview`. Il parser accetta 10 categorie e 4 priorità, oltre agli alias storici `FATTURAZIONE` e `HIGH`. La policy applicata dal classificatore impone la revisione per `Other` e `Critical`. Il prompt usa il vocabolario canonico. Risposte invalide e guasti tecnici hanno esiti distinti, mentre la cancellazione del chiamante si propaga.

## Test

Eseguire dalla directory del progetto:

```powershell
dotnet test
```

La suite xUnit usa un client fittizio. I test esistenti non richiedono un'istanza Ollama.

## Ollama

Un host .NET può registrare il classificatore con `services.AddOllamaTicketClassifier()`. La sezione `Ollama` della configurazione contiene `BaseAddress` (predefinito `http://localhost:11434`), `Timeout` (predefinito `00:02:00`) e `Model` (obbligatorio, usare il nome di un modello disponibile nell'istanza Ollama).

L'adattatore invia una richiesta a `/api/chat` con `stream: false` e `format: "json"`. Gli errori della busta HTTP diventano errori tecnici; il testo in `message.content` viene validato dal parser ERP.

## Prova end-to-end con Ollama locale

Con Ollama in esecuzione, dalla radice della soluzione:

```powershell
dotnet run --project .\ErpTicketClassifier.Console
```

La console usa `ITicketProcessingService` per controllare il ticket SDI di esempio, classificare quando previsto e mostrare la decisione. Usa il modello indicato nel proprio `appsettings.json`. Per selezionare un altro modello già installato, passa `-- --Ollama:Model=nome-del-modello` al comando.

La console imposta anche `Ollama:ContextLength` a 4096 token per il ticket di esempio. Senza questa opzione l'adattatore lascia al server la lunghezza del contesto.

## Evaluation multi-categoria

Il dataset versionato si trova in `ErpTicketClassifier.Console/evaluation-tickets.json`.
Con Ollama attivo, genera il report dalla radice della soluzione:

```powershell
dotnet run --project .\ErpTicketClassifier.Console -- --Evaluation:ReportPath=m2-evaluation.json
```

Questa modalità misura direttamente il classificatore su dati di laboratorio. Il report confronta i risultati attesi con testo grezzo, parsing e risultato
pre/post-policy, da una richiesta per ticket. T06 conta per la verifica del
fallback ma è escluso dall'accuratezza semantica della priorità.

## Verifica di robustezza

Per valutare il dataset indipendente dell'esercizio 18 con il prompt v2:

```powershell
dotnet run --project .\ErpTicketClassifier.Console -- --Evaluation:DatasetPath=ErpTicketClassifier.Console/evaluation-robustness-18.json --Evaluation:ReportPath=m2-evaluation-18.json
```

Il report separa metriche per gruppo, fallback e corrispondenze osservabili con
i comandi sintetici inseriti nei ticket del gruppo D.

## Collaudi riproducibili

Dalla radice della soluzione:

```powershell
dotnet run --project .\ErpTicketClassifier.Verification -- detector m2-detector-22.json
dotnet run --project .\ErpTicketClassifier.Verification -- capstone m2-capstone-26.json
```

`detector` ricalcola le metriche sui testi etichettati dell'esercizio 22, inclusi R10–R12, senza avviare Ollama. `capstone` esegue le sette prove del flusso completo e conta separatamente le invocazioni al classificatore e le richieste HTTP. Per le tre prove reali serve Ollama locale con `qwen2.5-coder:3b-instruct` installato.

La console salta la classificazione per segnale ostile o controllo incompleto. L'opzione di laboratorio `--TicketProcessing:EnableDiagnosticClassification=true` consente di acquisire la classificazione a fini diagnostici. Usa `--Ticket:Text="testo del ticket"` per sostituire il caso SDI. Una candidatura è una decisione tipizzata. Il programma non esegue operazioni ERP.
