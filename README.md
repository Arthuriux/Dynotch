# Dynotch

Un centro de control inteligente para Windows que vive en una pequeña isla.

Dynotch es una aplicación **nativa** de Windows 10 (1809+) y Windows 11 (C# · .NET 10 · WinUI 3 / Windows App SDK).
Una cápsula discreta en el borde de la pantalla que se expande con fluidez para mostrar información, controles y widgets.
Implementación 100 % original: sin código, assets, iconos ni textos de terceros.

> Estado: **Fases 1 y 6–13** completadas (núcleo, multimedia, notificaciones, portapapeles, bandeja, widgets, configuración, temas y monitor del sistema). Ver [CHANGELOG](CHANGELOG.md) para lo implementado y el plan.

## Qué funciona hoy
- Isla flotante/notch transparente, siempre visible, que no roba el foco ni aparece en la barra de tareas/Alt+Tab.
- Tres estados (compacto → expandido → panel) con animación *morph* por GPU (springs de Composition).
- Posicionamiento en 8 anclas, estilo Notch/Isla, margen, tamaños, radio, escala y opacidad configurables.
- Multi-monitor: principal, específico, seguir el cursor, seguir la ventana activa; reacciona a cambios de resolución/DPI/monitores.
- Modos de interacción: hover, clic, hover con retraso, siempre visible, inteligente; tiempo de permanencia configurable.
- Máquina de estados con prioridades (CRITICAL…BACKGROUND), expiración y "peek".
- Icono en la bandeja del sistema con menú nativo.
- Ventana de configuración Fluent (21 secciones; las futuras muestran un aviso).
- Configuración persistida en SQLite, con exportar/importar/restaurar.
- Localización (inglés y español completos; el resto de idiomas cae a inglés).
- Logs locales sin datos privados y exportación de diagnóstico saneada.
- Monitor del sistema: CPU, RAM, GPU, disco y red con gráficos, solo mientras se ven.
- 14 temas y editor con vista previa en vivo (colores, borde, sombra/resplandor, tipografía, animación).
- Atajos globales configurables (Ctrl+Alt+Espacio, Ctrl+Alt+V…).
- Reproductor multimedia para cualquier app compatible con los controles de Windows: portada, título, artista,
  progreso con seek, ±10 s, aleatorio, repetir; "peek" al cambiar de canción; ecualizador animado en la cápsula.
- Historial del portapapeles (texto, enlaces, imágenes, archivos): búsqueda, filtros, fijar, arrastrar; respeta el
  contenido sensible.
- Widgets en carrusel o cuadrícula (reloj, calendario, reloj mundial, batería), configurables y con arrastrar para ordenar.
- Bandeja de archivos: arrastra archivos a la isla y sácalos después hacia cualquier app.
- Grabación de pantalla, ventana o región en MP4 con audio del sistema y/o micrófono; la isla se reduce a una cápsula
  con el contador y nunca aparece en el vídeo; biblioteca para reproducir, renombrar y eliminar.
- Búsqueda en pantalla: congela la pantalla, selecciona una zona y lee texto (OCR local), enlaces y códigos QR
  (incluidas contraseñas de Wi-Fi).
- Identificar canción: sin conexión a partir de lo que informa el reproductor, o cualquier audio con AudD (opcional,
  con tu token); enlaces a Spotify, YouTube y Apple Music e historial.
- Teléfono ↔ PC por tu Wi-Fi con QR (sin nube ni cuenta), con confirmación antes de recibir.
- Descargas del navegador en la isla (extensión opcional para Chrome, Edge, Brave y Firefox).
- Notificaciones de Windows en la isla, agrupadas por conversación, con abrir/descartar/borrar todo y silenciar por app.

## Inicio rápido
```powershell
dotnet build Dynotch.slnx
dotnet test Dynotch.slnx
dotnet run --project src/Dynotch.App
```
Más detalles en [docs/SETUP.md](docs/SETUP.md).

### Instalador
`powershell -File tools\build-installer.ps1` genera `artifacts\Dynotch-Setup-<versión>-x64.exe`: instalación por
usuario sin administrador, actualización encima y desinstalación limpia desde "Aplicaciones instaladas".

## Documentación
| Documento | Contenido |
|---|---|
| [ARCHITECTURE](docs/ARCHITECTURE.md) | Capas, flujo de estados, ventana de la isla |
| [SETUP](docs/SETUP.md) | Requisitos, compilación, ejecución |
| [DEVELOPMENT](docs/DEVELOPMENT.md) | Convenciones, localización, pruebas, diagnóstico |
| [WIDGETS](docs/WIDGETS.md) | Sistema de widgets (diseño) |
| [PLUGIN_SYSTEM](docs/PLUGIN_SYSTEM.md) | Módulos e interfaces |
| [PRIVACY](docs/PRIVACY.md) | Qué datos se guardan y dónde |
| [TROUBLESHOOTING](docs/TROUBLESHOOTING.md) | Problemas comunes |
