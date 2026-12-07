# Privacidad

Por defecto Dynotch: **sin analíticas, sin publicidad, sin cuenta, sin conexión a Internet**.

| Dato | Dónde | Notas |
|---|---|---|
| Configuración | `%LOCALAPPDATA%\Dynotch\dynotch.db` | JSON en SQLite, solo local |
| Logs | `%LOCALAPPDATA%\Dynotch\logs\` | 7 días; sin contenido privado |
| Portapapeles fijado (y todo, si se activa) | `dynotch.db` + `clipboard\*.png` | solo local; se borra desde Configuración |
| Bandeja de archivos (solo si se activa "conservar") | `dynotch.db` | solo rutas; los archivos no se copian |
| Inicio con Windows | Acceso directo `Dynotch.lnk` en la carpeta Inicio del usuario | solo si el usuario lo activa |

- Notificaciones: se leen localmente del Centro de notificaciones de Windows, viven solo en memoria y nunca se
  escriben en logs ni en disco. "Mostrar el texto del mensaje" permite ocultarlas al compartir pantalla.
- Portapapeles: se ignora lo que las apps marcan como sensible (gestores de contraseñas). Por defecto solo se
  guardan en disco los elementos fijados. Nunca se sube nada.
- Multimedia: títulos y portadas tampoco se registran ni se guardan.
- Atajos: se usa `RegisterHotKey`, que solo avisa de las combinaciones configuradas; no hay hooks de teclado.
- Diagnóstico: el ZIP solo se crea cuando lo pides y se sanea (usuario, rutas, correos, SIDs, IPs, tokens).
- Monitor del sistema: todo se mide localmente. La única función que sale a Internet es la latencia (ping), que viene
  desactivada y avisa antes de activarse.
- Grabación: solo empieza cuando el usuario la pide (botón, atajo o menú) y Windows lo indica con un borde. Los vídeos
  se guardan en la carpeta elegida (por defecto Vídeos\Dynotch); la base de datos solo guarda ruta, fecha, duración y
  tamaño. Nada se sube.
- Búsqueda en pantalla: la pantalla solo se captura al iniciarla; la imagen vive en memoria y se descarta al cerrar.
  OCR y QR se procesan en el equipo. "Buscar en la web" solo abre el navegador si lo pulsas. Las contraseñas Wi-Fi se
  copian marcadas para quedar fuera del historial del portapapeles (de Windows y de Dynotch).
- Letras: por defecto solo se leen archivos .lrc de tu carpeta de letras. La búsqueda en línea (LRCLIB) es opcional,
  viene desactivada y avisa antes de activarse; envía a lrclib.net el título, artista, álbum y duración de la canción
  que suena, sin cuenta ni clave. Las letras encontradas se guardan solo en memoria.
- Teléfono ↔ PC: los archivos viajan solo por tu red local, nunca por Internet. La sesión la abres tú, caduca, usa un
  secreto aleatorio y pide confirmación antes de recibir cada archivo; lo recibido nunca se abre ni ejecuta solo.
- Navegador: la extensión solo envía datos de descargas y solo a este PC; el canal está limitado a tu usuario y Dynotch
  solo puede pausar, continuar o cancelar descargas. El registro se hace en HKCU y se quita con "Desconectar".
- Discord: desactivado por defecto; solo habla con la app de Discord de este PC y con discord.com para el inicio de
  sesión OAuth2 de tu propia aplicación. Client Secret y tokens cifrados con DPAPI; nunca se exportan.
- No se registra teclado, no se captura la pantalla en segundo plano y no se sube nada.
- Actualizaciones: "Buscar actualizaciones" viene desactivado. Activado, Dynotch pregunta a la API de GitHub una vez al
  día por la última versión publicada de github.com/Arthuriux/Dynotch; la petición solo lleva "Dynotch/" y el número
  de versión, sin cuenta ni identificador. "Buscar ahora" hace lo mismo una sola vez. El instalador solo se descarga
  si pulsas "Descargar e instalar", se comprueba contra el SHA-256 publicado con la versión (si no coincide se borra)
  y el propio instalador pregunta antes de actualizar.
- Toda integración online futura será opt-in y mostrará el aviso antes de activarse (§43).
