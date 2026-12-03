# Pendientes de Dynotch

Estado al 2026-12-02. Hechas: fases 1–22 (núcleo, multimedia, notificaciones, portapapeles, bandeja, widgets,
configuración, temas, monitor, grabación, búsqueda en pantalla, reconocimiento de canciones, teléfono ↔ PC y
descargas del navegador). Fuera de fase: temporizadores, alarma y Pomodoro (§27); centro de control, salida de audio y acciones del sistema
(§18, §19, §23, §30); indicadores de privacidad (§16); Bluetooth (§17); tareas, notas y accesos rápidos (§25, §26, §29).

## 1. Fases que faltan (orden de la especificación)

| Fase | Contenido | Notas |
|---|---|---|
| 19 | Controles de Discord (§33) | ✅ Hecha (falta probar con la app de Discord del usuario). |
| 20 | Optimización (§48) | ✅ Hecha: reposo 0,55 % de un núcleo, fuga de Configuración corregida. |
| 21 | Testing (§55) | ✅ Hecha: 324 unitarias + 12 de integración; guía manual en `PRUEBAS_MANUALES.md`. Temporizadores: pendientes hasta que exista la función (§27). |
| 22 | Instalador (§56) | ✅ Hecho: Setup.exe por usuario (instalar, actualizar, desinstalar limpio). Pendiente: firma de código y ARM64 (herramientas C++ ARM64). |

## 2. Secciones de la especificación sin fase propia (aún sin implementar)

| § | Función | Estado |
|---|---|---|
| 9 | Letras sincronizadas | Aplazada por el usuario. Página de ajustes en "próximamente". |
| 16 | Indicadores de privacidad (micrófono, cámara, ubicación en uso) | ✅ Micrófono y cámara (0.19.0; desde 0.22.1 con las APIs de captura, porque Windows reciente ya no actualiza el registro). Ubicación no: Windows no registra su uso de forma fiable. |
| 17 | Bluetooth (dispositivos, batería) | ✅ Hecho (0.20.0). La batería solo aparece si Windows la informa (manos libres y LE Battery Service). |
| 18 | Salida de audio (cambiar dispositivo, volumen) | ✅ Hecho (0.18.0). |
| 19 | Centro de control | ✅ Hecho (0.18.0). La cámara no se puede apagar desde una app: el botón abre su privacidad. |
| 23 | Centro de control (la especificación repite el §19; no hay clima) | ✅ Cubierto por el §19. |
| 25 | Tareas | ✅ Hecho (0.21.0): Hoy, Próximas y Completadas; prioridad, fecha y recordatorio. |
| 26 | Notas | ✅ Hecho (0.21.0): fijar, buscar, color y fecha; SQLite. |
| 27 | Temporizadores / Pomodoro | ✅ Hecho (0.17.0): cuenta atrás, cronómetro, alarma y Pomodoro; atajo Ctrl+Alt+T. |
| 29 | Accesos rápidos | ✅ Hecho (0.21.0): apps, carpetas, archivos y URLs con icono, nombre, comando y argumentos; arrastrar para ordenar. |
| 30 | Acciones del sistema | ✅ Hecho (0.18.0), con confirmación opcional para apagar, reiniciar y cerrar sesión. |
| 39 | Sistema de plugins | Solo documentado (`docs/PLUGIN_SYSTEM.md`). |
| 47 | Accesibilidad | Parcial (nombres de automatización, reducir movimiento); falta revisión completa. |
| 57 | Primer arranque | Solo un aviso; falta el asistente. |

## 3. Probado pero pendiente de verificación real

- Reconocimiento con AudD usando un token real, y captura del audio del sistema con música sonando.
- Transferencia desde un teléfono real (aviso del firewall la primera vez).
- Descargas del navegador: conexión verificada en Brave. Falta confirmar con una descarga real que la música
  mantiene la isla y que la descarga aparece al empezar y al terminar.

- Discord con la aplicación del usuario (Client ID/Secret, autorizar, controles en una llamada real).

## 4. Otros

- Git: el repositorio aún no está inicializado ni hay commits (el usuario lo dejó para después).
- La extensión se carga como "descomprimida"; publicarla en tiendas requiere cuentas de desarrollador.

---

# Plan de la Fase 19: controles de Discord (§33)

**Objetivo:** mostrar en la isla el canal de voz actual (servidor, canal, miembros hablando, micrófono, audio) con
silenciar, ensordecer y salir. Integración opcional, separada del núcleo, sin credenciales inseguras.

**Vía técnica (verificar contra la documentación oficial antes de implementar, regla 63):**
- Discord expone RPC local por la tubería `\\.\pipe\discord-ipc-0` … `-9` (marco: opcode + longitud + JSON).
- Requiere una aplicación propia en el portal de desarrolladores de Discord (client id) y autorización OAuth2 del
  usuario con permisos de voz (`rpc`, `rpc.voice.read`, `rpc.voice.write`).
- Riesgo principal: Discord restringe estos permisos de RPC; sin aprobación, solo funcionan para el dueño de la
  aplicación y sus probadores. Hay que confirmarlo y explicarlo en la interfaz.
- Cámara y compartir pantalla: no hay comandos RPC conocidos. Se mostrará "no disponible" según la regla 63, sin
  inventar.

**Diseño:**
1. Core `Discord/`: modelos (canal, miembros, estado de voz), `IDiscordClient`, `DiscordModule` con estados
   (desactivado, sin Discord abierto, pendiente de autorizar, conectado, en canal de voz).
2. Infrastructure: cliente IPC (marcos, handshake, AUTHORIZE/AUTHENTICATE, suscripción a eventos de voz, reconexión).
3. App: tokens cifrados con DPAPI (como AudD); vista en la isla (avatares/nombres, indicador de quién habla, botones
   silenciar/ensordecer/salir); página de ajustes con activación, client id y pasos.
4. Pruebas: protocolo y marcos con un servidor IPC falso, estados del módulo, parser de eventos.
5. Verificación con el Discord del usuario: es imprescindible, porque depende de la aprobación de Discord.

**Decisión pendiente del usuario:** crear la aplicación en el portal de desarrolladores de Discord (lo guiará la
página de ajustes) y aceptar que, sin aprobación de Discord, solo funcionará para su cuenta y sus probadores.
