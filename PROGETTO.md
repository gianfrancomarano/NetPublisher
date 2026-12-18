# PROGETTO.md — NetPublisher

## Meta

- Ultimo sync: 2026-11-20
- Esito: Distribuisci sulla riga Pubblicato; Compresso rispetta Percorso remoto

## Identità

- Nome: NetPublisher
- Tipo: host WPF portable
- TFM tipico: net48
- Distribuzione: zip SoftStore + CheckUpdate (non Velopack)

## Struttura

- Progetto host: `NetPublisher/NetPublisher.csproj`
- Progetto autonomo SoftStorePublica: `SoftStorePublica/SoftStorePublica.csproj`, condiviso con la soluzione SoftStore
- Soluzione: `NetPublisher.slnx`
- Entry: `App.xaml` → splash → `MainWindow`
- TFM/lang: net48, `LangVersion` 12 (evita binding Span/`ReadOnlySpan` su Trim con System.Memory)

## Dipendenze

CommonLibrary Net48 (AgentAiHelper, Themes, Controls, SoftStoreHelper); CheckUpdateHelper; Costura tipico Release (SoftStoreHelper/CU fuori Costura).

## Storage / config

SQLite host `NetPublisher.db` accanto exe; help HTML embed; `appsettings.json` embedded.

## Decisioni attive

- Avvio: `SplashAvvioWindow` + `AvvioSessioneHost` (progress per servizio reale)
- CheckUpdate: `VerificaSilenziosa` in background; header rosso `Theme.DangerButton` «Aggiornamenti disponibili» → `ForzaAggiornamento`; senza `CheckUpdate.last` l’update resta disponibile
- Header chrome: `Theme.ShellDarkButton`; tema Plus da `App.xaml` (`Theme/`), visibile anche in progettazione
- Combo Progetto / Profilo: auto-detect; browse `.csproj` / `.vbproj` (C# e VB)
- **Distribuisci** (`btnRunWorkflow` / `RunFullWorkflowAsync`): sulla riga cartella Pubblicato (`Theme.DangerButton`); `EnsurePublishedAsync` una volta, poi destinazioni abilitate dai flag Completo/Compresso/Git. Niente bottone «Pubblica locale» separato.
- Publish VS: `VisualStudioPublishService` — classic WPP → MSBuild `WebPublish`; SDK moderno → `dotnet publish`; SDK net4x / legacy → MSBuild `Rebuild;Publish`. Profilo FileSystem/Folder obbligatorio. Niente DTE.
- **Compresso**: zip + manifest sul **Percorso remoto** del profilo; fallback a `ProductPackages/{CODICE}` solo se path vuoto o `/`.
- FTP / Pubblicazione Completa: sempre `EnsurePublishedAsync` prima di ZIP/upload/Release (se chiamati da soli).
- Destinazione locale: `PublishDir`/`PublishUrl` del `.pubxml`, override UI se valorizzato.
- SQLite: `e_sqlite3.dll` accanto all’exe; dopo Build/Publish si elimina `runtimes\` (linux/osx/win multi-RID inutili).

## Debito / WIP

- `PublishOutputWindow` resta nel progetto ma non è più aperta da UI (era solo «Pubblica locale»).

## Path caldi

I percorsi seguenti sono relativi alla sottocartella `NetPublisher/`.

- `Services/VisualStudioPublishService.cs`
- `Services/WorkflowService.cs`
- `Services/SoftStoreProductPackageFtp.cs`
- `Services/SolutionBuildDetector.cs`
- `Services/GitHubReleaseService.cs`
- `Services/MsBuildLocator.cs`
- `MainWindow.xaml`
- `Resources/Help/manuale.html`
- `NetPublisher.csproj`
