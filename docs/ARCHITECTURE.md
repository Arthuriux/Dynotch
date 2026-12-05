# Arquitectura

## Capas
```
Dynotch.App  (WinUI 3, Win32 interop, UI)            ──► depende de ──►  Core, Infrastructure
Dynotch.Infrastructure (SQLite, logs, rutas)         ──► depende de ──►  Core
Dynotch.Core (dominio + lógica de aplicación, net10.0, sin APIs de Windows)
```
- **Core** es puro y 100 % testeable: máquina de estados, controlador de interacción, geometría de colocación,
  selección de monitor, modelo de configuración, localización y contratos de módulos.
- **Infrastructure** implementa persistencia (`SqliteDatabase` con migraciones por `PRAGMA user_version`,
  `SqliteSettingsStore`) y el logger de archivos.
- **App** contiene todo lo dependiente de Windows, encapsulado en `Platform/` (P/Invoke documentado) detrás de
  servicios (`Win32DisplayService : IDisplayService`, `TrayIcon`, `StartupRegistration`, `MonitorTracker`).

Inyección de dependencias con `Microsoft.Extensions.DependencyInjection` (raíz de composición: `App.xaml.cs`).

## Flujo de estados
```
 módulos / eventos ──Post(IslandActivity)──► IslandStateMachine ──StateChanged──► IslandWindow (contenido)
                                                   │                                   ▲
                                                   └─ActivityChanged─► IslandInteractionController ──PresentationChanged
 puntero / clic / bandeja ─────────────────────────────────────────────►┘
```
- **IslandStateMachine** decide *qué* se muestra: la actividad de mayor prioridad (empates: la más reciente).
  Las de menor prioridad esperan en cola y reaparecen al expirar/descartarse la superior.
- **IslandInteractionController** decide *cómo de grande*: `Hidden | Compact | Expanded | Panel`, según el modo
  (hover, clic, hover con retraso, siempre visible, inteligente), los "peeks", la pausa y el ocultado manual.
- Ambos usan `TimeProvider` (pruebas deterministas con `FakeTimeProvider`) y son thread-safe; la ventana
  re-encola en su `DispatcherQueue`.

## La ventana de la isla
- Se dimensiona **una sola vez** al tamaño máximo (panel + margen para sombra) y nunca se redimensiona al animar.
- **Transparencia por píxel**: `SystemBackdrop` con pincel transparente + `DwmExtendFrameIntoClientArea` (márgenes 0)
  + `DwmEnableBlurBehindWindow` con región vacía + `WM_ERASEBKGND` pintando negro (= alfa 0).
- **Render por GPU** (`IslandSurface`): un `CompositionRoundedRectangleGeometry` cuyo `Size`/`CornerRadius` se derivan
  por `ExpressionAnimation` de un `CompositionPropertySet`; los *springs* animan ese property set en el hilo del
  compositor (0 trabajo de CPU por fotograma). La misma geometría recorta el contenido XAML → efecto *morph*.
- **Entrada**: `SetWindowRgn` limita la ventana a la isla; al encoger se mantiene la región mayor hasta que la
  animación termina. Para salidas del puntero se consulta `GetCursorPos` (XAML informa la última posición interior).
- **Notch**: la forma se prolonga más allá del borde fusionado una distancia igual al radio, ocultando esas esquinas.
- No activa: `WS_EX_NOACTIVATE` + `WM_MOUSEACTIVATE → MA_NOACTIVATE`; nunca roba el foco.

## Módulos
Las funciones (multimedia, y en adelante notificaciones, portapapeles…) son `IIslandModule` registrados en DI y
arrancados por `ModuleHost` **fuera del hilo de UI** (`Task.Run`): una API del sistema lenta nunca congela la isla, y
un módulo que falla queda en `Faulted` sin afectar al resto. Los módulos solo hablan con la isla mediante
`IslandStateMachine.Post/Dismiss`; la UI lee el `Payload` de la actividad para pintarla.

### Multimedia (Fase 6)
```
GSMTC (Windows) ──eventos──► WindowsMediaProvider ──MediaSnapshot──► MediaModule ──Post(Media)──► IslandStateMachine
                                    ▲                                     │
            IslandWindow (botones) ─┴──── PlayPause/Next/Seek/Skip ◄──────┘
```
La posición no se sondea: `MediaSnapshot.EstimatePosition(now)` extrapola desde la última muestra y un ticker de 1 s
solo corre mientras el progreso está visible y la reproducción activa.

### Notificaciones (Fase 7)
```
UserNotificationListener ──(evento | sondeo 2 s + NotificationDiff)──► WindowsNotificationProvider
      ──Added/Removed──► NotificationModule ──► NotificationCenter (memoria, agrupado)
                                  └──Post(Notification, High, 6 s)──► IslandStateMachine
```
Sin identidad de paquete Windows no entrega el evento en tiempo real, así que el proveedor sondea (barato: solo ids;
el contenido se lee únicamente para las nuevas). Es la única excepción a "eventos antes que sondeo" y se documenta
en la configuración.

### Portapapeles (Fase 8)
```
WM_CLIPBOARDUPDATE ─► WindowsClipboardProvider ─(¿sensible? → descartar)─► ClipboardCapture
      ─► ClipboardModule ─► ClipboardHistory (memoria) ─► SqliteClipboardStore (fijados | todo)
                        └─Post(Clipboard, Normal, 3 s)─► IslandStateMachine
```
La isla es no activable; para escribir en la búsqueda se quita `WS_EX_NOACTIVATE` temporalmente y
`IslandInteractionController.SetHeld(true)` evita que se cierre al salir el puntero.

### Bandeja de archivos (Fase 9)
```
Explorer ──arrastrar──► IslandWindow (AllowDrop, DragEnter → IslandInteractionController.DragEntered)
          ──soltar──► FileTrayModule.AddPaths ─► TrayCollection (referencias) ─► SqliteFileTrayStore (opcional)
                               └─Post(FileDrop, Normal, 3 s)─► IslandStateMachine
Panel (vista Bandeja) ──DragStarting/SetStorageItems──► cualquier app
```
El panel tiene vistas (`PanelPage`: inicio, portapapeles, bandeja) que se alternan desde la cabecera y vuelven a
inicio al cerrarse el panel.

### Widgets (Fase 10)
`WidgetLayout` (Core, inmutable) → `WidgetLayoutService` (validación + guardado) → `WidgetHost` (App) que crea una
tarjeta por celda con un `FlipView` (carrusel) de `WidgetView`s. Cada `WidgetView` se diseña a 200×130 DIP y se
escala con un `Viewbox`; solo la página visible de cada carrusel recibe `SetActive(true)`.

### Temas (Fase 12)
`ThemeService.Effective` (tema activo o vista previa del editor) → `IslandPalette` recolorea en el sitio los pinceles
con nombre de la isla (`IslandPrimaryText`, `IslandCardBrush`, `IslandAccentBrush`…), así todo lo que los referencia se
actualiza sin reconstruir nada; `IslandSurface.SetTheme` aplica fondo, borde, rebote y los anillos de sombra (mismas
expresiones de Composition que la forma, infladas).

### Monitor del sistema (Fase 13)
Las métricas no tienen eventos, así que se muestrean; para cumplir §48 el muestreo depende de *leases*: cada widget
de monitor llama a `SystemMonitorService.Acquire()` al activarse y libera al ocultarse. Sin leases no hay temporizador.

### Grabación (Fase 14)
`RecordingModule` (Core) es la máquina de estados (Idle → Starting → Recording ⇄ Paused → Stopping) con reloj que se
detiene en pausa; publica la cápsula CRITICAL y añade el resultado a `RecordingLibrary`. `RecordingController` (App)
resuelve el destino (monitor, `GraphicsCapturePicker`, `RegionSelector`) y aplica `WDA_EXCLUDEFROMCAPTURE` a las
ventanas de Dynotch. `ScreenRecorder` (Platform): `Direct3D11CaptureFramePool` → textura "último fotograma" (recorte
de región en GPU) → hilo a ritmo constante → `MediaStreamSource` (vídeo BGRA + PCM 48 kHz) → `MediaTranscoder` a MP4.

### Búsqueda en pantalla (Fase 15)
`ScreenSearchController` oculta las ventanas de Dynotch de la captura (`RecordingController.HideFromCapture`), toma
una imagen GDI del monitor (`ScreenGrabber`) y abre `ScreenSearchWindow` con la imagen congelada. La región se pasa a
`ScreenSearchAnalyzer` (Core), que ejecuta en paralelo `IOcrProvider` (Windows.Media.Ocr) e `IQrDecoder` (ZXing.Net);
`QrContent` interpreta enlaces y redes Wi-Fi y `TextFinder` busca enlaces y coincidencias (sin acentos).

### Reconocimiento de canciones (Fase 16)
`SongRecognitionModule` elige: proveedor en línea activado y configurado (`AudDProvider`: `ILoopbackSampler` →
WAV → `AudDResponse.Parse`) o, si no hay, la sesión multimedia de Windows. Los resultados van a `ISongHistoryStore`.
`SongLinks` crea enlaces https (directos o búsquedas). Secretos: `ISecretStore` → `DpapiSecretStore`.

### Letras sincronizadas (§9)
`LyricsModule` (Core) escucha los cambios de pista de `IMediaProvider` y prueba los `ILyricsProvider` en orden:
`LocalLrcProvider` (archivos .lrc) y, si el usuario lo activa, `LrclibProvider`. `LrcParser` convierte LRC en
`LyricsDocument` (líneas con tiempo, búsqueda binaria de la línea activa). Resultados en caché por pista (30).
En la app, `LyricsView` se usa en la página Letras del panel y en el widget Letras; solo trabaja visible y su único
temporizador se programa para el siguiente cambio de línea. `ArtColors` saca el color dominante de la portada.

### Teléfono ↔ PC (Fase 17)
`PhoneTransferModule` (Core) abre una `TransferSession` (token, código, caducidad, límites, archivos ofrecidos) y la
sirve con `IPhoneTransferProvider` → `LocalTransferServer` (Infrastructure, `TcpListener` + HTTP/1.1 mínimo; HttpListener no
sirve sin administrador). Rutas bajo `/s/{token}/`; `/` y `/code` para el código. `TransferWindow` (App) muestra el QR
(ZXing) y pide la confirmación de cada archivo entrante.

### Descargas del navegador (Fase 18)
`extension/` (MV3, mismo `background.js` para Chromium y Firefox) → Native Messaging → `Dynotch.BrowserHost`
(retransmite JSON con marco de 4 bytes, sin interpretarlo; guarda hasta 100 mensajes si la app no está abierta) →
`PipeBrowserChannel` (tubería por usuario) → `BrowserDownloadsModule` (Core: validación, actividad, comandos en lista
cerrada). `NativeHostRegistration` escribe los manifiestos y las claves HKCU.

### Discord (Fase 19)
`DiscordModule` (Core) habla el RPC local con `DiscordFraming` sobre el `Stream` que da `IDiscordTransport`
(`PipeDiscordTransport`, Infrastructure). Peticiones con `nonce` esperan su respuesta; los eventos `DISPATCH` actualizan
canal y miembros. OAuth2 (canje y renovación) con `HttpClient`; secretos en `ISecretStore`.

## Persistencia
SQLite en `%LOCALAPPDATA%\Dynotch\dynotch.db`. Tablas: `Settings(Key, Value JSON, UpdatedAt)` y
`ClipboardItems` (migración 2), `FileTrayItems` (migración 3), `WidgetLayouts` (migración 4), `Themes` (migración 5), `Recordings` (migración 6) y `RecognizedSongs` (migración 7).
`SettingsService` valida (`SettingsNormalizer`), publica `Changed` y guarda con *debounce* (500 ms).
Nuevas tablas (§40) se añaden como migraciones nuevas al final de `SqliteDatabase.Migrations`.

## Rendimiento
- Reloj: un temporizador alineado al siguiente minuto. Ticker de 1 s solo mientras hay cuenta atrás/cronómetro visible.
- Seguir cursor: sondeo de 500 ms solo en ese modo; seguir ventana activa: `SetWinEventHook` (eventos).
- Medido (Debug, x64, 2026-12-02, con todos los módulos): ~0,55 % de un núcleo en reposo, ~175 MB privados, arranque
  < 1 s. Notificaciones: sondeo adaptativo. Ventana de configuración reutilizada (WinUI retiene memoria nativa por
  ventana creada). Liberación de memoria tras cerrar ventanas pesadas.

## Hoja de ruta
| Fase | Contenido | Estado |
|---|---|---|
| 1–5 | Solución, ventana, isla/notch, máquina de estados, animación | ✅ |
| 6 | Media (GlobalSystemMediaTransportControls) | ✅ |
| 7 | Notificaciones (UserNotificationListener) | ✅ |
| 8 | Portapapeles | ✅ |
| 9 | File tray (drag & drop) | ✅ |
| 10 | Motor de widgets | ✅ |
| 11 | Configuración completa (atajos, privacidad, diagnóstico) | ✅ |
| 12 | Temas + editor | ✅ |
| 13 | Monitor del sistema | ✅ |
| 14 | Grabación de pantalla | ✅ |
| 15 | Búsqueda en pantalla (OCR, QR) | ✅ |
| 16 | Reconocimiento de canciones | ✅ |
| 17 | Teléfono ↔ PC por red local | ✅ |
| 18 | Extensión del navegador (descargas) | ✅ |
| 19 | Discord (voz por RPC local) | ✅ |
| 20 | Optimización | ✅ |
| 21 | Testing: 324 unitarias + 12 de integración contra Windows real | ✅ |
| 22 | Instalador por usuario (Setup.exe nativo, actualización y desinstalación limpias) | ✅ |
| — | §27 Temporizadores: cuenta atrás, cronómetro, alarma y Pomodoro (`Core/Timers`, tabla `Timers`) | ✅ |
| — | §18/§19/§30 Centro de control: audio (`Platform/Audio/CoreAudioProvider`), brillo, radios, tema y acciones (`WindowsSystemControls`), `Core/ControlCenter` | ✅ |
| — | §16 Indicadores de privacidad: `Core/Privacy` (módulo y evaluación), `Platform/Privacy/ConsentStorePrivacyProvider` (sesiones de captura de Core Audio y monitor de actividad de cámara de Media Foundation vía `LiveCaptureMonitor`, más el almacén de consentimiento del registro para Windows anteriores; todo por avisos, sin sondeo) | ✅ |
| — | §17 Bluetooth: `Core/Bluetooth/BluetoothModule` (avisos, batería baja), `Platform/Bluetooth/WindowsBluetoothProvider` (DeviceWatcher clásico y LE agrupados por contenedor; batería por `PnpObjectWatcher` solo mientras está conectado) | ✅ |
| — | §25/§26/§29 Tareas, notas y accesos rápidos: `Core/Productivity` (módulos, cola de escritura en serie), `Infrastructure/Persistence/SqliteProductivityStores` (migración 9), página del panel `IslandWindow.Productivity`, widgets y `Settings/Pages/QuickLaunchPage` | ✅ |
