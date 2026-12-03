# Desarrollo

## Reglas
- Estabilidad > funcionalidad > optimización > estética.
- `Dynotch.Core` no puede referenciar APIs de Windows. Todo lo de plataforma va en `Dynotch.App/Platform` tras una interfaz.
- Solo APIs documentadas. Si una API no existe o cambió, investigar antes de implementar; nada inventado.
- Async con `CancellationToken`; nada de bucles de alta frecuencia; preferir eventos a sondeo.
- Ninguna excepción de un módulo debe tumbar la app (`ModuleHost`, `App.UnhandledException`).

## Localización
- Fuente única: `tools/strings.py` → genera `src/Dynotch.Core/Localization/Strings*.resx`
  (`python tools/strings.py`). No editar los `.resx` a mano.
- En código: `Loc.Get("Clave")` / `Loc.Format(...)`. En XAML: `{l:Loc Key=Clave}`.
- Para un idioma nuevo: añadir una columna en `STRINGS`, un `write()` y el código en `SatelliteResourceLanguages`.

## Pruebas
`tests/Dynotch.Tests` (xUnit). Temporizadores con `FakeTimeProvider`. Cubre máquina de estados, prioridades,
interacción, colocación, selección de monitor, configuración (normalización, serialización, debounce),
SQLite, localización y aislamiento de módulos, más cada módulo (portapapeles, atajos, temas, widgets, grabación,
búsqueda, canciones, teléfono, navegador, Discord).

```powershell
dotnet test tests/Dynotch.Tests -p:Platform=x64
```

### Pruebas de integración (§55)
`tests/Dynotch.IntegrationTests` ejecuta los proveedores **reales** de Windows de `Dynotch.App`:

| Área | Qué comprueba |
|---|---|
| Multi-monitor | Enumeración = `SM_CMONITORS`, un único principal en (0,0), áreas de trabajo dentro del monitor, sin solapes, búsqueda por punto, selección con monitor desconectado. |
| Monitor del sistema | Rangos válidos, RAM igual a `GlobalMemoryStatusEx`, la carga de CPU se detecta. |
| Multimedia | Publica su **propia** sesión (MediaPlayer silencioso): lectura, control play/pausa y cambio de estado. No toca la música del usuario; si Windows mantiene otra sesión como actual, solo comprueba la lectura. |
| Notificaciones | Solo lectura: sincronización inicial frente a `UserNotificationListener`. Nunca pide permiso, nunca borra ni imprime contenido. |
| Grabación | MP4 real del monitor principal, región impar con audio del sistema y pausa, errores de uso; detener al instante produce un archivo válido. Los vídeos se escriben en `%TEMP%` y se borran. |

Requisitos: sesión de escritorio iniciada (no servicio), x64 y Dynotch cerrado (bloquea sus DLL al compilar).

```powershell
dotnet test tests/Dynotch.IntegrationTests -p:Platform=x64
```

Las pruebas manuales que dependen de cuentas o dispositivos del usuario están en `docs/PRUEBAS_MANUALES.md`.

## Eventos de prueba
Configuración → Avanzado → *Eventos de prueba*: publica notificación (High), temporizador (Normal),
grabación (Critical) y portapapeles (Low) para probar prioridades y "peek" sin integraciones reales.

## Logging
Niveles DEBUG/INFO/WARNING/ERROR/CRITICAL. **Nunca** registrar contraseñas, tokens, contenido del portapapeles,
archivos, audio ni imágenes.

## Icono
`tools/generate-icon.ps1` regenera `Assets/Dynotch.ico` (arte original).
