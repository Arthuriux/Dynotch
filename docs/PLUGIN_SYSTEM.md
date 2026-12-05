# Sistema de módulos / plugins

## Módulos
`IIslandModule` (`Id`, `StartAsync`, `StopAsync`) gestionados por `ModuleHost`, que aísla fallos: si un módulo lanza
al arrancar se registra, queda en `Faulted` y los demás siguen.

Un módulo publica en la isla con `IslandStateMachine.Post(new IslandActivity { Id, Kind, Priority, Duration, RequestsPeek, ... })`.

## Contratos (§39)
Cada función se apoya en una interfaz del núcleo y en una implementación intercambiable, registrada en el contenedor
de dependencias (`App.xaml.cs`). Para cambiar o añadir un proveedor basta con registrar otra implementación.

| Interfaz | Proyecto | Implementación |
|---|---|---|
| `IWidget` (+ `WidgetDescriptor`) | App / Core | `WidgetView` y sus derivados, registrados en `WidgetRegistry` y `WidgetFactory` (ver WIDGETS.md) |
| `IMediaProvider` | Core | `WindowsMediaProvider` (GSMTC) + `MediaModule` |
| `ILyricsProvider` | Core | `LocalLrcProvider` (archivos .lrc) y `LrclibProvider` (en línea, opcional) + `LyricsModule` |
| `INotificationProvider` | Core | `WindowsNotificationProvider` + `NotificationModule` |
| `IClipboardProvider` | Core | `WindowsClipboardProvider` + `ClipboardModule` |
| `ISystemMonitor` / `ILatencyProbe` | Core | `WindowsSystemMonitor` (PDH) + `SystemMonitorService` |
| `IAudioProvider` | Core | `CoreAudioProvider` (MMDevice API) |
| `IBluetoothProvider` | Core | `WindowsBluetoothProvider` (DeviceWatcher de AEP + batería PnP) + `BluetoothModule` |
| `IScreenCaptureProvider` | Core | `ScreenRecorder` (`Windows.Graphics.Capture` + Media Foundation) + `RecordingModule` |
| `IOcrProvider` | Core | `WindowsOcrProvider` (`Windows.Media.Ocr`, local) |
| `IMusicRecognitionProvider` | Core | `AudDProvider` (en línea, opcional) + `SongRecognitionModule` |
| `IBrowserIntegration` | Core | `PipeBrowserChannel` (native messaging autenticado) + `BrowserDownloadsModule` |
| `IPhoneTransferProvider` | Core | `LocalTransferServer` (servidor LAN temporal + QR) + `PhoneTransferModule` |

Las implementaciones de Windows viven en `Dynotch.App/Platform` y `Dynotch.Infrastructure`.

## Añadir un proveedor de letras (ejemplo)
```csharp
public sealed class MyLyricsProvider : ILyricsProvider
{
    public string Id => "mine";
    public bool IsOnline => false; // true: solo se usa si el usuario activa las letras en línea
    public Task<LyricsDocument?> FindAsync(LyricsQuery query, CancellationToken ct) =>
        Task.FromResult(LrcParser.Parse(/* texto LRC */ null, Id));
}

// App.xaml.cs, junto a los demás proveedores (se prueban en orden de registro):
services.AddSingleton<ILyricsProvider, MyLyricsProvider>();
```
Si un proveedor lanza una excepción se registra en el log y se pasa al siguiente; el reproductor sigue funcionando.
