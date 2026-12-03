# Sistema de módulos / plugins

## Módulos
`IIslandModule` (`Id`, `StartAsync`, `StopAsync`) gestionados por `ModuleHost`, que aísla fallos: si un módulo lanza
al arrancar se registra, queda en `Faulted` y los demás siguen.

Un módulo publica en la isla con `IslandStateMachine.Post(new IslandActivity { Id, Kind, Priority, Duration, RequestsPeek, ... })`.

## Contratos (§39) — preliminares
| Interfaz | Fase | Implementación prevista |
|---|---|---|
| `WidgetDescriptor` + `WidgetView` | 10 ✅ | `WidgetRegistry` / `WidgetFactory` (ver WIDGETS.md) |
| `IMediaProvider` | 6 ✅ | `WindowsMediaProvider` (GSMTC) + `MediaModule` |
| `INotificationProvider` | 7 ✅ | `WindowsNotificationProvider` + `NotificationModule` |
| `IClipboardProvider` | 8 ✅ | `WindowsClipboardProvider` + `ClipboardModule` |
| `ISystemMonitor` / `ILatencyProbe` | 13 ✅ | `WindowsSystemMonitor` (PDH) + `SystemMonitorService` |
| `IAudioProvider` | post-MVP | Core Audio (MMDevice API) |
| `IBluetoothProvider` | 17 ✅ | `WindowsBluetoothProvider` (DeviceWatcher de AEP + propiedad PnP de batería) + `BluetoothModule` |
| `IScreenCaptureProvider` | 14 | `Windows.Graphics.Capture` + Media Foundation |
| `IOcrProvider` | 15 | `Windows.Media.Ocr` (local) |
| `IMusicRecognitionProvider` | 16 | proveedor intercambiable, siempre opt-in |
| `IBrowserIntegration` | 18 | native messaging autenticado |
| `IPhoneTransferProvider` | 17 | servidor LAN temporal + QR |

Los contratos se finalizan en la fase correspondiente; cambiarlos antes no rompe nada porque aún no hay implementaciones.
