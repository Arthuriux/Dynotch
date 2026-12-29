# Changelog

## [0.26.0] — 2026-12-28 · Discord en la isla compacta

### Añadido
- En una llamada de Discord, la isla compacta muestra el estado de tu voz: micrófono normal, en verde mientras hablas,
  tachado en rojo si estás silenciado y audífonos tachados en rojo si estás ensordecido.
- Cuando alguien habla, su nombre aparece en verde en lugar del canal. Si hablan varios, salen los dos primeros y
  cuántos más. El nombre se mantiene un momento al callarse, para que no parpadee entre palabras.

### Cambiado
- Durante la llamada la isla compacta ya no muestra la hora, para dejar espacio a los nombres.
- Isla expandida: el icono de la llamada y el botón de silenciar muestran el micrófono tachado cuando estás silenciado.

### Corregido
- El texto de la isla compacta quedaba un píxel más abajo que el icono.

## [0.25.1] — 2026-12-27 · La isla vuelve a quedar encima

### Corregido
- La isla podía quedarse detrás de las ventanas hasta reiniciar Dynotch: a veces Windows le quitaba "siempre encima" y
  aceptaba la petición de devolverlo sin aplicarla. Ahora Dynotch comprueba que se aplicó y, si no, lo restaura.
- Una ventana "siempre encima" que aparecía sin activarse (superposiciones de juegos, herramientas) tapaba la isla
  hasta cambiar de ventana. Ahora la isla vuelve arriba enseguida, sin tomar el foco.

## [0.25.0] — 2026-12-18 · Se adapta a cualquier tamaño

### Añadido
- Configuración → Isla: botón para restaurar los tamaños (anchos, altos, redondeado, margen, escala y opacidad) sin
  cambiar la posición, el estilo ni el comportamiento.
- Editor de tema: al cambiar un color, la fuente u otro valor, la isla real se abre unos segundos para verlo, en la
  forma elegida con los botones Compacta, Expandida o Panel.
- Panel angosto con música y notificaciones: una campana con el número de notificaciones, dentro de la tarjeta de
  música, cambia a la lista; una nota musical vuelve al reproductor.

### Cambiado
- "Pausar" la isla ahora se llama "No molestar" y usa una luna, que se enciende mientras está activo.
- La portada de la música conserva la forma de la imagen, así que las miniaturas de video ya no se recortan en
  cuadrado, y en la isla expandida crece o se encoge con el alto.
- Isla expandida angosta: los controles de música pasan a una segunda fila; si tampoco hay alto, queda solo reproducir
  y la rueda del ratón cambia de canción.
- Panel bajo: los botones de letras e identificar canción vuelven, en la fila de controles.
- Panel angosto: el reproductor ocupa toda la fila, la hora usa una letra más chica y la fecha se oculta.
- Centro de control: con poco alto, los botones quedan solo con icono y la página se desplaza.
- Los widgets aprovechan el ancho de su tarjeta y ya no crecen sin límite en paneles grandes.
- Configuración: el contenido queda junto al menú también con la ventana maximizada.

### Corregido
- Los avisos de la isla expandida (Copiado, notificaciones…) se ajustan al alto en vez de cortarse.
- Temporizadores y Tareas: en paneles angostos los botones ya no se enciman.
- Encabezado de Notificaciones: el título y "Borrar todo" ya no se enciman.
- Apariencia: la barra de desplazamiento ya no tapa los botones del editor de tema.
- Error que se registraba al abrir la ventana de configuración.

## [0.24.1] — 2026-12-14 · Panel más compacto

### Añadido
- Al dejar el cursor sobre una notificación de la isla aparece el mensaje completo (solo si está activada la vista
  previa del contenido).

### Cambiado
- La tarjeta de multimedia del panel se reacomoda según el alto del panel en vez de cortar los botones: con poco alto
  quita los tiempos y la línea de origen, y al mínimo pone la portada a la izquierda, a todo el alto, con el título, la
  barra y los controles (aleatorio, anterior, reproducir, siguiente y repetir) a su derecha.

### Corregido
- La ventana de configuración con fondo acrílico o Mica Alt registraba un error repetido al cambiar el tema del
  sistema.
- Discord: el registro anota cada cambio de estado de la conexión y, si falta configuración, qué parte falta, para
  poder diagnosticar cuándo deja de conectarse.

## [0.24.0] — 2026-12-10 · La isla se aparta

### Añadido
- La isla se aparta sobre ventanas maximizadas o a pantalla completa (por ejemplo, un navegador con muchas pestañas):
  en reposo se vuelve una línea fina y se puede hacer clic en lo que hay debajo. Al dejar el cursor sobre la línea se
  agranda y, tras un momento, la isla se abre; el atajo de abrir la isla también la trae. Las notificaciones y demás
  actividades se siguen mostrando.
- Configuración → Isla: color de la línea (por defecto el acento del tema), cuánto reposar sobre ella antes de que se
  abra, y sobre qué apps se aparta (solo las de la lista, todas, o todas menos las de la lista). La lista se edita
  eligiendo entre las apps abiertas, con su icono y su nombre; las apps de la Tienda (Configuración, Calculadora…)
  también cuentan.
- Alt + clic atraviesa la isla: mientras se mantiene Alt con el cursor encima, la isla se aparta y el clic llega a lo
  que hay debajo.

## [0.23.4] — 2026-12-08 · Vista previa de la isla

### Añadido
- Vista previa de la isla en Configuración → Isla: los botones Compacta, Expandida y Panel la muestran así unos
  segundos. Al mover un control de tamaño o forma (anchos y altos, redondeado, margen, escala, opacidad) la isla se
  abre en esa forma y se ve cambiar mientras lo ajustas. Redondeado, margen, escala, opacidad y los controles de
  Apariencia (transparencia, borde, sombra, rebote) mantienen la vista previa abierta (por ejemplo, el panel) o, si no
  hay ninguna, la abren expandida.

### Cambiado
- El redondeado está solo en Configuración → Isla (antes aparecía también en Apariencia y era el mismo ajuste). Se
  quitó de Apariencia la tarjeta "Desenfoque", que no era un ajuste.
- "Opacidad" en Isla pasa a llamarse "Opacidad de toda la isla" (atenúa también texto e iconos) y en Apariencia
  "Transparencia del fondo" (solo el fondo, guardada con el tema), cada una con su explicación.

### Corregido
- Al encender el equipo y abrir el navegador aparecía "Descarga completada" por descargas antiguas: el navegador las
  revisa al arrancar y la extensión las volvía a enviar. Ahora solo se avisa de una descarga que se vio en curso en
  esta sesión. Extensión 1.3.1: ya no reenvía esas revisiones.
- Mover un control deslizante de Apariencia (sombra, rebote, borde, opacidad) dejaba la ventana de configuración en
  blanco hasta soltarlo. La página solo se funde cuando cambia el aspecto de la propia ventana.
- "Margen respecto al borde" no hacía nada con el estilo Notch, sin decir por qué: ahora está desactivado en ese
  estilo y explica que solo se aplica a la isla flotante.
- La isla podía quedarse con las esquinas cuadradas si un ajuste cambiaba justo mientras pasaba de panel a
  expandida.
- La ventana de configuración con fondo acrílico o Mica Alt ya no cambia a color sólido o a Mica al perder el foco.

## [0.23.3] — 2026-12-08 · Corrección

### Corregido
- Actualizar podía fallar con "IO_SharingViolation_NoFileName" cuando algún programa abierto desde Dynotch (un
  navegador, el propio instalador lanzado desde "Buscar actualizaciones") seguía usando la carpeta de instalación
  como carpeta de trabajo. Dynotch ya no presta su carpeta a los programas que abre, y el instalador, si la carpeta
  sigue ocupada, reemplaza los archivos de dentro en lugar de la carpeta entera. Si un archivo concreto está
  bloqueado, todo vuelve a quedar como estaba y el mensaje dice qué programa lo usa.
- Los errores del instalador se muestran con un texto legible en lugar del código interno.

## [0.23.2] — 2026-12-07 · Corrección

### Corregido
- Cambiar el fondo, el menú o el estilo de la ventana de configuración (Configuración → Apariencia) podía cerrar
  Dynotch. Ocurría con el fundido de la ventana entera mientras se cerraba la lista desplegable; ahora solo se funde la
  página. Además, el material de fondo y los colores solo se vuelven a aplicar cuando de verdad cambian.

## [0.23.1] — 2026-12-06 · Karaoke, buscador de opciones y apariencia de la configuración

### Añadido
- Buscar actualizaciones (§43), en Configuración → General. Es opcional y viene desactivado: activado, consulta una
  vez al día la última versión publicada en GitHub y, si hay una nueva, lo avisa en la isla. "Buscar ahora" lo
  comprueba al momento. "Descargar e instalar" baja el instalador, comprueba su SHA-256 contra el publicado y lo abre;
  si no coincide, lo borra. Solo se envía el número de versión de Dynotch.
- Karaoke palabra por palabra (§9): las letras .lrc con tiempo por palabra (LRC mejorado, `<mm:ss.xx>`) iluminan
  cada palabra al cantarse en la línea actual, en la página Letras y en el widget. Las letras con tiempo solo por
  línea se resaltan como antes.
- Teléfono: Configuración → Teléfono y la ventana de transferencia muestran qué teléfono está conectado (iPhone,
  iPad o el modelo Android, con su dirección en la red local), si la sesión espera a que se conecte uno o si el
  teléfono se fue (cerró la página o apagó la pantalla).
- Navegador: Configuración → Navegador indica también los navegadores que estuvieron conectados en esta sesión y a
  qué hora se desconectaron.
- Extensión 1.3.0: su ventana dice a qué versión de Dynotch y desde qué navegador está conectada y desde qué hora.
  Si no hay conexión, explica el motivo y tiene un botón "Reintentar". Si el navegador no encuentra el registro,
  indica que hay que recargar la extensión o cerrar el navegador por completo.
- Apariencia de la ventana de configuración (Configuración → Apariencia → Ventana de configuración): estilo según
  Windows, claro, oscuro o como la isla (con los colores del tema activo); fondo Mica, Mica Alt, acrílico o sólido;
  menú de secciones a la izquierda, arriba o solo con iconos; color de acento de la isla en interruptores,
  deslizadores y selección; y modo compacto (tarjetas más bajas, títulos más pequeños y descripciones al pasar el
  ratón). Los cambios se aplican al momento con un fundido suave y sin perder la posición de la página. Con alto
  contraste de Windows se usan siempre los colores del sistema.
- Buscador en la configuración: el cuadro "Buscar opciones" encuentra cualquier opción por su nombre, su descripción
  o su sección (sin importar acentos ni mayúsculas), abre la sección y lleva a la opción, que se resalta un momento.
- Notificaciones más legibles en la isla: al llegar una notificación, la isla muestra un icono de app más grande, la
  app y la hora arriba, el remitente en letra grande y el mensaje en todas las líneas que caben. Nueva opción
  Configuración → Notificaciones → Tamaño del texto (normal, grande o muy grande). El icono de la app se ve sin el
  círculo gris detrás y recortado a su dibujo (los logotipos de Windows traen mucho margen transparente), también en
  la lista del panel. También se elige el tamaño del icono (según el texto, pequeño, mediano o grande) y qué va
  detrás (nada, un recuadro gris o uno del color de acento).
- Botón "Prueba de notificaciones" en Configuración → Notificaciones: muestra en la isla una notificación de ejemplo
  con las opciones actuales, sin tener que ir a Avanzado. La prueba de Avanzado también usa ya el diseño real.
- La isla se ajusta a la notificación: un mensaje corto la abre más pequeña y uno largo o una conversación la agranda
  (hasta un poco más que el tamaño expandido). Se ven también los mensajes anteriores del mismo chat (hasta 3) encima
  del último, y a la derecha los botones "Abrir" y "Descartar". Las tres cosas se pueden cambiar en
  Configuración → Notificaciones.
- Notificaciones del panel con el teclado: Tab llega a cada una, Intro o Espacio abre la aplicación y Supr o
  Retroceso la descarta.

### Corregido
- El instalador con `--dry-run --silent` ya no instala: `--dry-run` nunca cambia nada, con o sin ventanas
  (también al desinstalar).
- Una notificación que llegaba durante una llamada de Discord desaparecía casi al instante: la llamada se actualiza
  cada vez que alguien empieza o deja de hablar, y cada actualización le quitaba el sitio. Ahora una actividad que
  solo se actualiza conserva su lugar, y la notificación se ve completa antes de que vuelva la llamada. Lo mismo
  aplica a la música, las descargas y los demás avisos que se refrescan solos.
- Lectores de pantalla: los controles deslizantes de Isla, Apariencia y Letras, los botones de color de Apariencia
  y los botones "Añadir" de Accesos rápidos no tenían nombre; ahora se anuncian con el título de su opción.

### Eliminado
- "Identificar canción" ya no aparece en la app (panel, menú de la bandeja y Configuración → Multimedia). El único
  servicio que reconoce cualquier audio, AudD, es de pago, y no hay uno gratuito que identifique un fragmento de una
  canción ya empezada. La isla sigue mostrando lo que suena con la información que da el reproductor.
- La opción "Límite de FPS" de Apariencia. La isla anima con el compositor de Windows, que sigue la frecuencia de la
  pantalla, así que la opción no cambiaba nada. Los archivos de configuración que la tengan se siguen leyendo.

## [0.23.0] — 2026-12-04 · Letras sincronizadas, bienvenida y accesibilidad

### Añadido
- Letras sincronizadas (§9): página Letras en el panel (botón de nota en la tarjeta multimedia) con la línea actual
  resaltada y centrada mientras suena la canción. Al desplazarte a mano, el seguimiento automático se detiene un
  momento, y al hacer clic en una línea la reproducción salta ahí. Widget Letras para fijarlas (línea anterior,
  actual y siguiente). En Configuración → Letras se eligen el tamaño, la alineación y el fondo dinámico con el color
  de la portada.
  Fuentes: archivos .lrc locales y, de forma opcional (desactivada por defecto), LRCLIB en línea, sin clave. Los
  proveedores son intercambiables (`ILyricsProvider`).
  Funciona también con videos del navegador (YouTube): antes de buscar se limpian del título las etiquetas como
  "(Official Music Video)", "[Lyrics]" o "| Video oficial", el artista repetido y los nombres de canal ("VEVO",
  "- Topic"). Si la letra encontrada no coincide con la duración del video, se muestra sin sincronizar.
  El fondo dinámico toma solo el tono de la portada, siempre con la misma intensidad; las portadas sin un color claro
  (miniaturas negras o grises) conservan el fondo de la isla.
- Bienvenida del primer arranque (§57): la primera vez que se abre el panel tras instalar aparece una sola página con
  cuatro consejos y el botón "Empezar". No vuelve a salir.
- Deslizar una notificación del panel hacia un lado (con ratón, lápiz o dedo) la descarta, igual que la ×.
- Accesibilidad (§47): con un tema de alto contraste de Windows, la isla usa los colores del sistema, con borde
  sólido y sin transparencia ni sombra. Si "Efectos de animación" está desactivado en Windows, la isla se comporta
  como con "Reducir movimiento".
- Sistema de plugins (§39): las 12 interfaces del núcleo llevan los nombres de la especificación (`IWidget`,
  `IScreenCaptureProvider`, `IBrowserIntegration`, `IPhoneTransferProvider`…), más `ILyricsProvider`.
  PLUGIN_SYSTEM.md explica cómo registrar un proveedor nuevo.
- 22 pruebas unitarias y 1 de integración nuevas.

## [0.22.4] — 2026-12-04 · Abrir Dynotch otra vez

### Añadido
- Abrir Dynotch cuando ya está en marcha (menú Inicio, acceso directo) abre el panel de la isla en la instancia que
  ya se ejecuta, igual que un clic en el icono de la bandeja. Antes la segunda copia se cerraba sin hacer nada. El
  arranque al iniciar sesión no abre el panel.

## [0.22.3] — 2026-12-03 · La isla siempre encima

### Corregido
- La isla podía quedar debajo de otras ventanas: al abrir una página que necesita el teclado (portapapeles, notas,
  tareas) y no conseguir el foco, el respaldo de activación le quitaba el modo "siempre encima" hasta reiniciar.
  Ahora ese respaldo conserva el modo en las ventanas que ya lo tenían.
- Otra ventana "siempre encima" (superposiciones, herramientas de la barra de tareas) podía tapar la isla. Ahora la
  isla vuelve a ponerse encima cada vez que cambia la ventana activa, por evento y sin sondeo, sin tomar el foco.

## [0.22.2] — 2026-12-03 · Iniciar con Windows

### Corregido
- "Iniciar con Windows" no abría Dynotch al iniciar sesión: Windows omitía su entrada de la clave Run del registro
  sin dejar ningún error. Ahora la app y el instalador crean un acceso directo en la carpeta de Inicio del usuario.
  La entrada antigua del registro se convierte automáticamente al abrir la app o al actualizar con el instalador.
  1 prueba de integración nueva.

## [0.22.1] — 2026-12-03 · Indicadores de privacidad en Windows recientes

### Corregido
- El indicador de micrófono y cámara no aparecía en compilaciones recientes de Windows (p. ej. 26300): Windows ya no
  actualiza el registro mientras una app graba (guarda el uso en una base de datos protegida). Ahora la detección
  usa las APIs documentadas: sesiones de audio de captura (Core Audio) para el micrófono y el monitor de actividad de
  sensores de Media Foundation para la cámara, con avisos y sin sondeo. El registro se sigue leyendo en Windows
  anteriores. Funciona también con micrófonos virtuales (SteelSeries Sonar). 2 pruebas de integración.

## [0.22.0] — 2026-12-03 · Botones del panel configurables

### Añadido
- Ajustes → Isla → "Botones del panel": elegir qué botones muestra la cabecera y arrastrarlos para cambiar su orden;
  botón para restablecerlos.
- Los botones ocultos quedan en un menú "Más" (⋯), que solo aparece si hay alguno oculto. Configuración siempre va al
  final. Los atajos de teclado siguen funcionando aunque el botón esté oculto.
- Con 11 botones o menos en pantalla vuelven a medir 34 px. 3 pruebas unitarias.

## [0.21.0] — 2026-12-02 · Tareas, notas y accesos rápidos (§25, §26, §29)

### Añadido
- Página "Tareas y notas" en el panel (nuevo botón de lista):
  - tareas con vistas Hoy, Próximas y Completadas; añadir rápido con Intro; editar título, prioridad, fecha y
    recordatorio; completar y eliminar (§25). El recordatorio abre la isla y envía un aviso de Windows;
  - notas rápidas con búsqueda (sin distinguir mayúsculas ni acentos), color, fijar, fecha y eliminar; se guardan
    al dejar de escribir (§26).
- Accesos rápidos (§29): aplicaciones, carpetas, archivos y URLs con icono propio o personalizado, nombre, comando y
  argumentos; se ordenan arrastrando en Ajustes → Accesos rápidos.
- Widgets nuevos: Tareas (las de hoy), Nota (la fijada o la última) y Accesos rápidos.
- Todo se guarda en SQLite (migración 9). 7 pruebas unitarias nuevas.

### Cambiado
- Los botones de la cabecera del panel son algo más pequeños (32 px) para que quepa el nuevo.

## [0.20.0] — 2026-12-02 · Bluetooth (§17)

### Añadido
- Aviso en la isla al conectar un dispositivo Bluetooth ("ROG Cetra conectado", con su batería) y al desconectarlo.
- En el centro de control, una pastilla por dispositivo conectado con su icono (auriculares, ratón, teclado, mando…)
  y su batería ("Auriculares 85%").
- Aviso único de batería baja (umbral configurable, 15% por defecto; vuelve a avisar tras cargar).
- Ajustes → Bluetooth: activar, avisos de conexión, batería baja y umbral.
- 10 pruebas unitarias y 6 de integración (solo lectura).

### Notas técnicas
- Dispositivos emparejados clásicos y LE con `DeviceWatcher` sobre endpoints de asociación, agrupados por contenedor
  (unos auriculares emparejados por los dos modos son un solo dispositivo).
- La batería es la propiedad PnP que muestra la propia Configuración de Windows; se vigila solo mientras el
  dispositivo está conectado. Dynotch nunca se conecta a los dispositivos (leer GATT los despertaría y gastaría
  batería). Todo por eventos, sin sondeo.

## [0.19.0] — 2026-12-02 · Indicadores de privacidad (§16)

### Añadido
- Puntos en la isla mientras una app usa el micrófono (naranja) o la cámara (verde); la isla se abre un momento con
  el nombre de la app cuando empieza a usarlos.
- En el panel, una píldora en lugar de la fecha: al pulsarla muestra qué apps usan qué y desde cuándo, con un enlace
  a la privacidad de Windows.
- Ajustes → Privacidad: activar los indicadores y el aviso al empezar.
- 5 pruebas unitarias y 1 de integración (solo lectura).

### Notas técnicas
- Windows no tiene API pública para esto: se lee el almacén de consentimiento (`CapabilityAccessManager\ConsentStore`),
  el mismo que usa su indicador de la barra de tareas. Los cambios llegan por `RegNotifyChangeKeyValue` y al salir
  la app; no hay sondeo. Las entradas viejas que deja una app que se colgó se descartan comprobando que el proceso
  sigue vivo y ya existía cuando empezó el uso. Nada sale del PC.

## [0.18.0] — 2026-12-02 · Centro de control (§18, §19, §23, §30)

### Añadido
- Página "Centro de control" en el panel (botón de controles deslizantes):
  - volumen, silencio y selector de salida de audio con un clic (§18);
  - brillo de todas las pantallas que lo permiten: WMI en portátiles, DDC/CI en monitores externos;
  - modo oscuro, Wi‑Fi y Bluetooth (si Windows deja cambiarlos; si no, se abre su configuración), silencio del
    micrófono, privacidad de la cámara y captura de pantalla (§19);
  - bloquear, suspender, cerrar sesión, reiniciar y apagar, y accesos a Configuración, Administrador de tareas,
    Explorador y sonido (§30).
- Apagar, reiniciar y cerrar sesión piden confirmación (se puede desactivar).
- Los cambios de volumen hechos con el teclado u otra app se ven un momento en la cápsula ("45%"); los hechos desde
  Dynotch no la interrumpen.
- Ajustes → "Audio y centro de control": salida predeterminada, aviso de volumen y confirmación.
- Argumento de desarrollo `--panel:<Página>` (p. ej. `--panel:Control`) para abrir el panel en una página.
- 12 pruebas unitarias y 3 de integración contra Windows real (solo lectura).

### Notas técnicas
- Windows no tiene API pública para cambiar la salida predeterminada: se usa `IPolicyConfig`, la interfaz que usa su
  propio panel de sonido (estable desde Windows 7; la usan EarTrumpet y SoundSwitch). Si falla, se abre la
  configuración de sonido.
- Nueva dependencia: `System.Management` (WMI, brillo en portátiles).

## [0.17.0] — 2026-12-02 · Temporizadores (§27)

### Añadido
- Cuenta atrás, cronómetro, alarma y Pomodoro (`Dynotch.Core/Timers/TimersModule.cs`). Varios a la vez; se guardan en
  SQLite (migración 8, tabla `Timers`) y siguen al reiniciar. Lo que terminó con Dynotch cerrado no suena después.
- La cápsula compacta muestra el tiempo ("25:34"); con música sonando, el tiempo aparece a la derecha del título.
- Vista ampliada con tiempo, progreso, pausar y detener; al terminar, el icono parpadea (fijo con "reducir movimiento").
- Página "Temporizadores" en el panel (botón del reloj o Ctrl+Alt+T): botones rápidos, minutos a medida, cronómetro,
  Pomodoro, alarma con hora y la lista de activos con sus controles.
- Al terminar: sonido de alarma de Windows elegible (se repite hasta descartarlo, máximo un minuto) y notificación de
  Windows opcional; pulsarla abre la página de temporizadores.
- Ajustes → Temporizadores: sonido con botón "Probar", notificación, duraciones del Pomodoro, descanso largo cada N,
  inicio automático de la fase siguiente y botones rápidos.
- 11 pruebas nuevas (módulo con reloj simulado, formato, ajustes y almacén SQLite).

### Corregido
- Las notificaciones de la propia Dynotch ya no vuelven a la isla como si fueran de otra app.
- Al cerrar, la configuración se liberaba dos veces y registraba un error ("Failed to save settings on shutdown").

## [0.16.0] — 2026-12-02 · Fase 22: instalador

### Añadido (§56)
- `Dynotch-Setup-<versión>-x64.exe` (`tools/build-installer.ps1`): instalador propio en Native AOT con la app
  *self-contained* dentro (89 MB), elegido en lugar de MSIX por la virtualización del registro/AppData y la firma.
- Instalación por usuario sin administrador, acceso en Inicio, entrada en "Aplicaciones instaladas", "Iniciar con
  Windows" opcional y apertura de la isla al terminar (§57).
- Actualización encima: cierre ordenado de Dynotch (nuevo evento `Local\Dynotch.Exit.*` que la app escucha), cambio de
  carpeta completo y vuelta atrás si falla. Conserva datos y la elección de inicio.
- Desinstalación limpia: app, acceso, entrada, inicio con Windows y registro del navegador de esta instalación; datos
  solo si el usuario lo marca; las grabaciones nunca se borran. `--silent`, `--dir`, `--dry-run`…
- Puente del navegador publicado en Native AOT (funciona sin .NET instalado).
- Nombres compartidos app ↔ instalador en `Dynotch.Core/Installation/ProductInfo.cs`.
- 10 pruebas del instalador en un entorno aislado (carpetas temporales y raíz de registro propia) y un ciclo real
  verificado: instalar → abrir → actualizar con la app abierta → desinstalar (25 comprobaciones).

### Corregido durante las pruebas
- Cerrar el diálogo (Esc, Alt+F4, la X) contaba como "Instalar": el botón de aceptar tiene ahora su propio id.
- Desmarcar "Iniciar con Windows" quitaba también la entrada de otra compilación; ahora solo la de esta instalación.
- Chrome, Edge y Brave comparten manifiesto: al desinstalar, borrar el primero dejaba las otras claves colgando.
- Con Dynotch abierto se pedía una segunda confirmación; ahora el primer diálogo avisa de que se cerrará.

## [0.15.0] — 2026-12-02 · Fase 21: testing

### Añadido (§55)
- Proyecto `tests/Dynotch.IntegrationTests`: 12 pruebas contra los proveedores reales de Windows — multi-monitor,
  monitor del sistema, multimedia (con una sesión propia, sin tocar la música del usuario), notificaciones (solo
  lectura) y grabación (MP4 real, región con audio y pausa). Ver `docs/DEVELOPMENT.md`.
- `docs/PRUEBAS_MANUALES.md`: lista guiada de lo que solo puede probarse con cuentas o dispositivos del usuario.
- Prueba de Discord: el clic en "Conectar" no se pierde si coincide con el intento automático.

### Corregido
- Grabación: detenerla justo después de iniciarla fallaba ("el receptor no procesó ninguna muestra"); ahora escribe
  un fotograma y el archivo es válido. Encontrado por las pruebas de integración.
- Discord: "Conectar" no hacía nada con la función desactivada. Ahora la activa, guarda los campos escritos y reutiliza
  la conexión abierta para pedir la autorización.

## [0.14.0] — 2026-12-02 · Fases 19 y 20: Discord y optimización

### Añadido — Controles de Discord (§33)
- Llamada de voz en la isla (prioridad ALTA, §38): canal, servidor, miembros, quién habla (resaltado), estado de
  micrófono/audio y botones silenciar, ensordecer y salir.
- Cliente propio del **RPC local documentado** de Discord: tubería `\?\pipe\discord-ipc-{n}` (se prueban 0–9, el
  rango no está documentado), marco opcode + longitud, handshake, `AUTHORIZE`/`AUTHENTICATE`, `GET_SELECTED_VOICE_CHANNEL`,
  `GET_VOICE_SETTINGS`/`SET_VOICE_SETTINGS`, `SELECT_VOICE_CHANNEL` (null para salir) y eventos de voz/habla.
- Requiere la aplicación de Discord del propio usuario (Client ID + Client Secret cifrado con DPAPI). Tokens cifrados y
  renovados solos; al arrancar nunca abre la ventana de autorización por su cuenta.
- Desactivado por defecto; módulo separado del núcleo. Configuración → Discord con pasos y estado real.
- Límites documentados: los permisos de voz son solo para apps aprobadas (sin aprobación: dueño + hasta 50 probadores);
  cámara y compartir pantalla no existen en el RPC, así que no se ofrecen (regla 63).
- 7 pruebas nuevas con un "Discord falso" sobre una tubería real. Verificado contra el Discord real: handshake con
  Client ID ficticio → `CLOSE {"code":4000,"message":"Invalid Client ID"}`.

### Optimizado (§48)
- Reposo: 0,86 % → 0,55 % de un núcleo. Sondeo de notificaciones adaptativo (2 s con uso; 6 s tras 2 min sin
  entrada). GC de estación sin hilo concurrente, `ConserveMemory`, sin retener memoria virtual.
- Ventanas pesadas (biblioteca, canciones, teléfono, búsqueda) liberan memoria 2 s después de cerrarse.
- Fuga corregida: cada apertura de Configuración dejaba ~6 MB; ahora la ventana se reutiliza (se oculta y suelta su
  página) y la memoria se estabiliza (~198 MB tras 12 aperturas, antes creciendo sin límite).
- El puente del navegador ya no carga las DLL de la app (no bloquea actualizaciones).

## [0.13.0] — 2026-12-01 · Fases 17 y 18: teléfono ↔ PC y descargas del navegador

### Añadido — Teléfono ↔ PC (§32)
- Sesión de transferencia por la **red local** (sin nube ni cuenta ni app en el teléfono): QR con la dirección, código
  temporal de 6 dígitos (se bloquea tras 5 fallos), caducidad (5–60 min) y límite por archivo configurables.
- Servidor HTTP/1.1 mínimo propio (`LocalTransferServer`) en un puerto aleatorio de la IP de la red: secreto de 128 bits
  en la ruta, cabeceras acotadas, tiempos de espera, CSP estricta, una petición por conexión.
- **Confirmación en el PC antes de recibir** cada archivo (no se lee ni un byte antes); nombres saneados (sin rutas,
  reservados ni caracteres inválidos), nunca sobrescribe, escritura a `.partial` y renombrado al terminar.
- PC → teléfono: eliges archivos y aparecen en la página del teléfono para descargar.
- Ventana "Teléfono ↔ PC", botón "Teléfono" en la bandeja de archivos de la isla, menú de la bandeja y Configuración →
  Teléfono. Lo recibido puede ir también a la bandeja de archivos.

### Añadido — Descargas del navegador (§31)
- Extensión opcional (Manifest V3) para Chrome, Edge y Brave, y para Firefox (complemento temporal). Solo envía nombre,
  ruta, tamaño, progreso, velocidad, tiempo restante y estado de las descargas.
- Comunicación local segura: Native Messaging (solo la extensión con ID permitido puede iniciar el puente) →
  `Dynotch.BrowserHost.exe` → tubería con nombre `CurrentUserOnly` (solo tu usuario, sin acceso remoto).
- La isla muestra "Descargando… 72% · 8.4 MB/s · 0:12" con pausar, continuar, cancelar y, al terminar, abrir archivo
  o carpeta. Los comandos hacia la extensión son una lista cerrada (pause/resume/cancel); "Abrir" nunca ejecuta programas.
- Configuración → Navegador: conectar/desconectar los navegadores (registro por usuario en HKCU) y abrir la carpeta de
  la extensión con instrucciones.
- 40 pruebas nuevas (incluido el servidor real por loopback). Total: 315.

### Corregido (extensión 1.2.0)
- La extensión no volvía a conectarse tras un primer fallo (el reintento se perdía al suspenderse el service worker) y
  al haber descargas reintentaba cada segundo, lo que hacía parpadear su ventana. Ahora reintenta en cada descarga y
  cada minuto (`chrome.alarms`), como mucho cada 15 s, y solo muestra "Conectada" cuando Dynotch responde (`welcome`).
- Icono con ventana de estado que explica el error exacto; estado real ("Conectado ahora: Brave") en Configuración;
  registro de diagnóstico del puente (`logs\browserhost.log`, sin contenido de descargas).
- Causa del fallo en Brave del usuario: el navegador seguía en segundo plano desde antes del registro; tras cerrarlo
  del todo, Brave encontró el puente y se conectó (verificado en su perfil).

### Cambiado
- Prioridades de las descargas: el progreso va en prioridad baja (la música y otras actividades conservan la isla);
  al empezar hay un aviso de 3 s y al terminar "Descarga completada" se muestra unos segundos por encima.

### Verificado en vivo
- Sesión abierta desde la isla: QR + código, respuesta en la IP de la red local, token falso → 404, código erróneo →
  403, cierre de sesión → puerto cerrado.
- Puente del navegador de extremo a extremo: anfitrión → app → isla → "Cancelar" → comando de vuelta por stdout.
- Registro y eliminación de las claves de Chrome, Edge, Brave y Firefox.

## [0.12.0] — 2026-12-01 · Fase 16: reconocimiento de canciones

### Añadido
- **Identificar canción** (tarjeta multimedia y tarjeta Actividad del panel, menú de la bandeja, Configuración →
  Multimedia). Muestra canción, artista, álbum, portada, servicio y botones para Spotify, YouTube y Apple Music
  (enlace directo si el servicio lo da; si no, búsqueda en ese servicio) y copiar información.
- Proveedores intercambiables (`IMusicRecognitionProvider`, §10):
  - **Sin conexión** (predeterminado): nombra lo que el reproductor informa a Windows; no captura ni envía audio.
  - **AudD en línea** (opcional, desactivado, con aviso "necesita conexión a Internet"): graba unos segundos del audio
    del PC (WASAPI loopback, 16 kHz mono), los envía a `https://api.audd.io/` con el token del usuario y lee
    `apple_music`/`spotify`. Si no suena nada, no se envía. El token se guarda cifrado con DPAPI, fuera de la
    configuración y de las exportaciones.
- Historial local (tabla `RecognizedSongs`, migración 7) con eliminar y borrar todo; se puede desactivar.
- Ventana "Canciones identificadas".
- 17 pruebas nuevas. Total: 275.

### Limitaciones conocidas
- Sin servicio en línea, en vídeos (YouTube…) se muestra el título del vídeo, no la canción que suena.
- AudD es un servicio de pago por uso: hace falta una cuenta y un token propios.

## [0.11.0] — 2026-11-30 · Fase 15: búsqueda en pantalla (OCR)

### Añadido
- **Buscar en pantalla** (Ctrl+Alt+S, botón 🔍 del panel o menú de la bandeja): congela el monitor del puntero (sin
  Dynotch en la imagen), seleccionas una zona y se analiza **localmente**.
- OCR con `Windows.Media.Ocr` (idiomas instalados en Windows; selector en Configuración). Las zonas pequeñas se
  amplían ×2 para leer mejor el texto de interfaz y las enormes se reducen al límite del motor.
- Detección de enlaces (solo http/https), **códigos QR** con ZXing.Net ("Código QR detectado": abrir/copiar enlace;
  redes Wi-Fi: nombre, seguridad y **copiar contraseña** fuera del historial del portapapeles) y texto plano.
- Tarjeta de resultados junto a la selección: texto seleccionable, **buscar en la selección** (resalta las palabras en
  la imagen, sin distinguir mayúsculas ni acentos), copiar texto, copiar/guardar imagen (PNG en Imágenes\Dynotch) y
  "Buscar en la web" (solo al pulsarlo; Bing, Google o DuckDuckGo).
- Configuración → Búsqueda en pantalla: idioma del OCR, buscador y carpeta de imágenes.
- 13 pruebas nuevas. Total: 258.

## [0.10.0] — 2026-11-30 · Fase 14: grabación de pantalla

### Añadido
- Grabación de **pantalla actual** (la del puntero), **otra pantalla**, **ventana** (selector del sistema) o **región**
  (superposición para dibujar el rectángulo; Esc cancela). MP4 H.264 + AAC con Windows.Graphics.Capture y el
  `MediaTranscoder` de Media Foundation (codificador por hardware si existe). 30/60 fps y tres calidades; lo que supera
  4K se reduce. Los fotogramas se copian en la GPU (Direct3D 11, Vortice) y se emiten a ritmo constante.
- Audio del sistema (WASAPI loopback), micrófono, ambos o ninguno (NAudio). Cada paquete se coloca en una línea de
  tiempo común según el reloj de grabación, así el audio sigue sincronizado tras silencios y pausas.
- Durante la grabación la isla se reduce a una **cápsula mínima** (punto rojo + duración); al pasar el cursor muestra
  duración, nivel del micrófono, pausar/continuar y detener. Prioridad CRITICAL.
- La isla y las ventanas de Dynotch **no aparecen en el vídeo** (`SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`).
- **Biblioteca de grabaciones**: reproducir, abrir ubicación, cambiar nombre (validado) y eliminar (a la papelera). Se
  abre al terminar (configurable). Tabla `Recordings` (migración 6).
- Ctrl+Alt+R inicia/detiene; menú de la bandeja con "Iniciar/Detener grabación" y "Grabaciones"; página "Grabar
  pantalla" en el panel; Configuración → Grabación (destino del atajo, audio, micrófono, fps, calidad, cursor, carpeta).
- Robustez: comprobación de espacio libre (500 MB), nombres únicos, al cerrar la app se guarda la grabación en curso,
  si se cierra la ventana grabada o se pierde la GPU se detiene y guarda, los intentos fallidos no dejan archivos vacíos.
- 32 pruebas nuevas. Total: 245.

### Limitaciones conocidas
- Windows dibuja un borde amarillo alrededor de lo que se captura (requisito del sistema en apps sin empaquetar).
- Mientras se graba, las capturas de pantalla de otras apps tampoco ven la isla (misma exclusión).

## [0.9.0] — 2026-11-30 · Fase 13: monitor del sistema

### Añadido
- `WindowsSystemMonitor` con APIs documentadas: CPU (`GetSystemTimes`), frecuencia efectiva (PDH `Processor Frequency`
  × `% Processor Performance`), RAM (`GlobalMemoryStatusEx`), GPU % y VRAM usada (PDH `GPU Engine` / `GPU Adapter
  Memory`), disco (PDH `PhysicalDisk`: uso, lectura, escritura), red (estadísticas de interfaces) y temperatura de zona
  térmica ACPI cuando Windows la expone. Lo que no existe en el equipo se muestra como "no disponible".
- `SystemMonitorService`: muestrea **solo mientras algún widget de monitor está en pantalla** (sistema de *leases*),
  con intervalo de 1/2/5 s e historial de 60 muestras para los gráficos.
- Latencia opcional por ping, **desactivada por defecto** y con aviso "necesita conexión a Internet" (§43).
- 6 widgets nuevos: CPU, Memoria RAM, GPU, Almacenamiento, Red (valor + detalle + mini-gráfico) y Sistema (barras de
  las métricas elegidas). El layout predeterminado incluye Sistema.
- Configuración → Monitor del sistema: intervalo, métricas del widget Sistema y latencia.
- 16 pruebas nuevas. Total: 213.

### Limitaciones conocidas
- Temperatura de GPU: no hay API documentada independiente del fabricante (requiere NVAPI/ADL): no se muestra.
- La temperatura de CPU depende de que el equipo exponga una zona térmica ACPI (en muchos de escritorio no existe).

## [0.8.0] — 2026-11-30 · Fase 12: temas

### Añadido
- `IslandTheme` + 14 presets originales de §34: Midnight, Carbon, Glass, Frost, Emerald, Crimson, Ocean, Violet, Mono,
  Light, Aurora, Minimal, Cyber y Custom. Cada tema controla fondo, opacidad, borde y grosor, acento, texto e iconos,
  sombra/resplandor (color, intensidad, tamaño), rebote de la animación y tipografía. Prueba automática de contraste
  texto/fondo en todos los presets.
- `ThemeService`: tema activo, vista previa temporal, guardar (los incluidos se guardan como copia), eliminar,
  exportar/importar JSON validado (nunca sobrescribe) y restaurar predeterminado. Tabla `Themes` (migración 5).
- La isla entera es tematizable: pinceles con nombre recoloreados en el sitio (XAML, código y widgets), modo claro de
  los controles para temas claros y tipografía heredada.
- **Sombra/resplandor propio**: anillos concéntricos por GPU que siguen la animación (el `DropShadow` de Windows no
  funciona en ventanas transparentes). Permite el neón del tema Cyber.
- Configuración → Apariencia: galería con miniaturas, editor con vista previa en vivo en la propia isla, guardar,
  descartar, exportar, importar, restaurar y eliminar; redondeado, velocidad y "reducir movimiento".
- 17 pruebas nuevas. Total: 197.

### Limitaciones conocidas
- **Sin desenfoque (blur)**: Windows aplica el acrílico a toda la ventana rectangular, no a la forma redondeada y
  animada de la isla; simularlo comprometería la estabilidad. Se explica en el editor.

## [0.7.0] — 2026-11-30 · Fase 11: configuración

### Añadido
- **Atajos globales** (§46) con `RegisterHotKey` (WM_HOTKEY, sin hooks de teclado): Ctrl+Alt+Espacio abrir la isla,
  Ctrl+Alt+M multimedia, Ctrl+Alt+V portapapeles (con la búsqueda lista para escribir), Ctrl+Alt+W widgets,
  Ctrl+Alt+B bandeja.
  Un panel abierto con atajo se queda abierto (con foco) hasta Esc o un clic fuera.
- Configuración → Atajos: grabador de combinaciones (Retroceso quita, Esc cancela; los atajos se suspenden mientras
  grabas), estado por atajo (activo, en uso por otra app, repetido, desactivado, próximamente) y restablecer.
- Configuración → Privacidad (§43): lo que Dynotch nunca hace, funciones en línea (ninguna activa), qué se guarda en
  este PC con tamaños, y borrar historial del portapapeles, bandeja y registros.
- **Exportar diagnóstico** (§49) en Avanzado: ZIP con registros, información del sistema y configuración, **saneados**
  (`DiagnosticsSanitizer`: ruta y nombre de usuario, correos, SIDs, IPs y tokens).
- Las secciones de fases futuras explican qué contendrán y en qué fase llegan.
- 20 pruebas nuevas. Total: 180.

## [0.6.0] — 2026-11-30 · Fase 10: motor de widgets

### Añadido
- `WidgetRegistry` (catálogo de tipos; los widgets futuros se registran ahí) y `WidgetFactory` en la app.
- `WidgetLayout` inmutable: celdas en columnas, cada celda es un carrusel. Cubre los tres modos de §22
  (carrusel, cuadrícula y cuadrícula + carrusel) y sus operaciones: añadir, eliminar, duplicar, ocultar, configurar,
  mover/ordenar (arrastrar), ancho de celda (redimensionar), añadir/eliminar celdas, columnas. Validación de layouts
  dañados o con tipos desconocidos.
- `WidgetLayoutService`: guardado con *debounce* en la tabla `WidgetLayouts` (migración 4).
- Widgets: **Reloj**, **Calendario** (mes con hoy resaltado), **Reloj mundial** (por defecto Nueva York, Londres,
  Tokio; hasta 6 ciudades configurables, con "mañana/ayer" y diferencia horaria) y **Batería** (eventos de
  `PowerManager`; "Sin batería" en equipos de escritorio).
- Rendimiento: cada widget solo trabaja mientras es la página visible de su carrusel y el panel está abierto
  (reloj: 1 vez por minuto; calendario: a medianoche; batería: solo eventos).
- Aislamiento: un widget que falla se sustituye por "Este widget no está disponible" sin afectar al resto.
- Isla: vista "Widgets" en el panel (cuadrícula de carruseles con indicador de páginas); en el inicio, la tarjeta libre
  muestra el primer carrusel. Botón "Personalizar" que abre Configuración → Widgets.
- Configuración → Widgets: modo, columnas, celdas (ancho, añadir widget, eliminar), widgets con arrastrar para
  ordenar/mover entre celdas, ocultar, duplicar, eliminar y configurar (ciudades del reloj mundial).
- 18 pruebas nuevas. Total: 160.

## [0.5.0] — 2026-11-30 · Fase 9: bandeja de archivos

### Añadido
- La isla es destino de arrastrar y soltar: al arrastrar archivos encima se abre (en cualquier modo de interacción)
  y muestra "Suelta para guardar en la bandeja"; al soltar: "Archivo guardado temporalmente".
- `FileTrayModule` / `TrayCollection`: los elementos son **referencias** a los archivos originales (no se copian);
  sin duplicados, más recientes primero, máximo 200. Los que se mueven o borran desaparecen al abrir la bandeja.
- Panel con vistas (inicio · portapapeles · bandeja) desde la cabecera. Bandeja: icono real del archivo (miniatura de
  Windows), tamaño y carpeta, mostrar en la carpeta, quitar, doble clic para abrir, **arrastrar cada archivo o todos**
  a Explorer, Discord, Photoshop, Paint, navegador…
- Abrir seguro: programas y scripts (.exe, .bat, .ps1, .msi, .lnk…) se muestran en su carpeta, nunca se ejecutan.
- Persistencia opcional ("Conservar la bandeja al cerrar"): solo rutas, tabla `FileTrayItems` (migración 3).
  Desactivada por defecto: la bandeja vive mientras Dynotch está abierto.
- Configuración → Archivos. Evento de prueba "Archivo de prueba a la bandeja". 10 pruebas nuevas. Total: 142.

### Corregido
- La fecha de la cabecera del panel se recorta con "…" en lugar de quedar bajo los botones.
- En la vista expandida, "Copiado" y "Archivo guardado temporalmente" usan todo el ancho (sin reloj).

## [0.4.0] — 2026-11-29 · Fase 8: portapapeles

### Añadido
- `WindowsClipboardProvider`: `AddClipboardFormatListener` (WM_CLIPBOARDUPDATE, sin sondeo) + API WinRT del
  portapapeles. Texto, enlaces, imágenes (normalizadas a PNG, máx. 40 MP) y archivos.
- **Privacidad**: se ignora el contenido marcado como sensible (`ExcludeClipboardContentFromMonitorProcessing`,
  `CanIncludeInClipboardHistory = 0`, `Clipboard Viewer Ignore`), como hacen los gestores de contraseñas. Verificado.
- `ClipboardHistory` / `ClipboardModule`: duplicados agrupados (sube arriba conservando fijado), fijar, límite
  configurable (50/100/250/500/personalizado, los fijados no cuentan), filtros (todo, texto, enlaces, imágenes,
  archivos) y búsqueda.
- Persistencia: tabla `ClipboardItems` (migración 2) e imágenes PNG en `%LOCALAPPDATA%\Dynotch\clipboard`.
  Por defecto solo sobreviven los **fijados** (como el historial de Windows); "Conservar el historial" guarda todo.
  Las imágenes huérfanas se limpian al iniciar.
- Isla: "Copiado" breve al copiar; botón de portapapeles en el panel con búsqueda, filtros y lista. Cada elemento:
  tocar = copiar de nuevo, fijar, abrir, eliminar y **arrastrar** a cualquier app. Borrar historial.
- Búsqueda con teclado: la isla se activa temporalmente al tocar el cuadro de búsqueda y se mantiene abierta
  (`SetHeld`) hasta que pierde el foco; Enter copia el primer resultado, Esc cierra.
- "Abrir" seguro: solo enlaces http(s); los archivos se muestran en el Explorador (nunca se ejecutan).
- Configuración → Portapapeles. 26 pruebas nuevas. Total: 132.

## [0.3.1] — 2026-11-29 · Títulos multimedia

### Añadido
- `MarqueeText`: los títulos multimedia largos se desplazan en bucle continuo (pausa de 1,8 s al inicio de cada vuelta,
  ~32 DIP/s, animado en el compositor); los cortos se centran. Aplicado a la cápsula compacta, la vista expandida y el
  panel (título, artista y app centrados). Solo se mueve el texto de la vista visible; con "Reducir movimiento" queda
  estático con puntos suspensivos.
- Eventos de prueba → "Multimedia, título largo" para comprobar el desplazamiento sin depender de la música actual.

## [0.3.0] — 2026-11-29 · Fase 7: notificaciones

### Añadido
- `WindowsNotificationProvider` sobre `UserNotificationListener`. Verificado en Windows 11: una app **sin empaquetar
  puede leer** las notificaciones, pero el evento en tiempo real `NotificationChanged` falla (0x80070490) sin
  identidad de paquete. El proveedor intenta el evento y, si no está disponible, compara los ids cada 2 s.
  Con la versión empaquetada (Fase 22) pasará solo a eventos.
- `NotificationCenter`: agrupa por app + conversación (título), p. ej. "WhatsApp · Mamá — 3 mensajes nuevos".
- `NotificationModule`: actividad *Notification* de prioridad **High** durante 6 s (interrumpe el reproductor,
  nunca una grabación), "peek" opcional, abrir la app (`shell:AppsFolder\<AUMID>`), descartar (también del Centro de
  notificaciones), borrar todo, silenciar apps.
- Isla: icono de la app en el estado expandido (si Windows lo expone; si no, inicial/campana) y tarjeta
  "Notificaciones" en el panel junto al reproductor.
- Configuración → Notificaciones: activar, mostrar texto del mensaje (desactivar al compartir pantalla), "peek",
  estado del acceso y silenciar por app.
- 18 pruebas nuevas. Total: 106.

### Corregido (Fase 6)
- La miniatura del vídeo anterior se quedaba al pasar a algo sin portada: la portada se relee en cada cambio de
  metadatos y `MediaArtTracker` descarta la imagen residual de otra pista (5 pruebas).
- El botón reproducir/pausa quedaba blanco al pasar el cursor: ahora usa el mismo estilo que anterior/siguiente y
  todos los botones de la isla tienen colores de hover legibles.
- Cápsula: barras de ecualizador animadas (en el compositor, sin CPU) mientras suena algo; icono de música en pausa.
- `dotnet build Dynotch.slnx` compilaba la app como AnyCPU/ARM64 en otra carpeta; la solución ahora solo usa x64.

### Limitaciones conocidas
- "Responder" no es posible: la API de lectura de Windows no expone las acciones de las notificaciones.
- El contenido de las notificaciones vive solo en memoria; no hay historial persistente (por privacidad).

## [0.2.0] — 2026-11-29 · Fase 6: multimedia

### Añadido
- `WindowsMediaProvider` sobre `GlobalSystemMediaTransportControlsSessionManager` (Windows 10 1809+): sigue la sesión
  multimedia actual de cualquier app compatible (Spotify, navegadores, Reproductor multimedia, VLC…). 100 % por eventos.
- `MediaModule` (Core): publica la actividad *Media* (prioridad Normal), hace "peek" solo al cambiar de canción
  y filtra las actualizaciones de la línea de tiempo (la UI extrapola la posición; solo un salto > 1,5 s cuenta como seek).
- Vistas: cápsula compacta (título + estado), expandida (portada, título/artista, progreso, anterior/reproducir/siguiente)
  y panel (reproductor completo: seek, ±10 s, aleatorio, repetir, tiempos, app de origen). Botones según las
  capacidades que anuncia cada app.
- Configuración → Multimedia: activar, "peek" al cambiar de canción, mostrar portada.
- `ActivityPeek`: una actualización de la actividad actual también puede hacer "peek" si esa publicación lo pide.
- 22 pruebas nuevas (extrapolación, nombres de apps, filtrado, peek, prioridad, comandos). Total: 83.

### Corregido
- Los módulos arrancan fuera del hilo de UI: la petición del gestor de sesiones multimedia bloqueaba la isla.

### Notas
- La portada y los metadatos nunca se registran en logs ni se guardan en disco.

## [0.1.0] — 2026-11-29 · Fase 1: núcleo

### Añadido
- Solución `Dynotch.slnx`: `Dynotch.Core` (net10.0, sin dependencias de Windows), `Dynotch.Infrastructure`
  (SQLite, logs), `Dynotch.App` (WinUI 3, Windows App SDK 1.8, sin empaquetar), `Dynotch.Tests` (xUnit, 61 pruebas).
- Ventana de la isla: transparente por píxel, siempre visible, `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`, región de entrada
  ajustada a la isla (los clics alrededor llegan a las ventanas de debajo).
- Superficie por GPU (`IslandSurface`): forma redondeada de Composition con tamaño/radio animados por *springs*
  y la misma geometría recortando el contenido XAML (efecto *morph*).
- `IslandPlacementCalculator`: 8 anclas, Notch/Isla, margen, DPI, multi-monitor.
- `IslandStateMachine` + `IslandPriority`; `IslandInteractionController` con 5 modos de interacción.
- Bandeja del sistema (Shell_NotifyIcon v4, se re-registra si Explorer se reinicia).
- Configuración: General, Apariencia, Isla, Avanzado (eventos de prueba), Acerca de; resto como marcadores.
- Inicio con Windows (clave Run del usuario), instancia única, primer arranque con una sola pista.
- Contratos preliminares de §39 (`IWidget`, `IMediaProvider`, …) y `ModuleHost` con aislamiento de fallos.

### Corregido
- La configuración abierta desde el panel de la isla (o la bandeja) quedaba detrás de la ventana activa: la isla nunca
  se activa, así que Windows rechazaba el cambio de primer plano. `WindowActivation.BringToFront` lo garantiza.
- Línea clara en el borde superior del estilo Notch: `SetBorderAndTitleBar(false, false)` dejaba `WS_DLGFRAME`
  (marco de 3 px). La ventana ahora es un `WS_POPUP` puro y `WM_NCCALCSIZE` elimina el área no cliente; además el
  contenido ya no queda desplazado 3 px.
- Los botones de icono de la isla ahora tienen nombre accesible (lectores de pantalla / UI Automation).
- El logger escribe con acceso compartido y reintentos; ninguna excepción puede detener el registro.

### Limitaciones conocidas
- ~~Sin sombra~~ — resuelto en 0.8.0 con anillos propios.
- **Sin desenfoque (blur)**: el acrílico real de escritorio aplica a toda la ventana; por eso la opacidad por defecto es 100 %.
- Idiomas distintos de inglés/español muestran inglés hasta tener traducción.
