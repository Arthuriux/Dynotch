# Pruebas manuales de Dynotch

Lo que las pruebas automáticas no pueden cubrir: depende de cuentas, dispositivos o permisos del usuario.
Marca cada punto al comprobarlo. Si algo falla, el registro está en `%LOCALAPPDATA%\Dynotch\logs`.

## 1. Discord (§33)
Requisito: tu aplicación en https://discord.com/developers/applications.
- [ ] En el portal, **OAuth2 → Redirects** contiene `http://127.0.0.1` (sin ella Discord responde
      `Missing "redirect_uri"`).
- [ ] Configuración → Discord: Client ID y Client Secret escritos; **Conectar** abre la ventana de autorización en
      Discord.
- [ ] Tras aceptar, el estado pasa a "Conectado".
- [ ] Al entrar en un canal de voz aparece la llamada en la isla con canal, servidor y miembros.
- [ ] Quien habla se resalta.
- [ ] Silenciar y ensordecer cambian el estado en Discord y en la isla.
- [ ] Salir cuelga la llamada y la isla la quita.
- [ ] Al reiniciar Dynotch se reconecta solo, sin volver a pedir autorización.

## 2. Reconocimiento de canciones con AudD
- [ ] Configuración → Multimedia: token de AudD guardado y función activada.
- [ ] Con música sonando, "Identificar canción" muestra título y artista.
- [ ] Sin sonido, avisa de que no oye nada (no envía nada a Internet).
- [ ] La canción queda en el historial (bandeja → Canciones).

## 3. Teléfono ↔ PC
- [ ] Iniciar transferencia; la primera vez Windows pregunta por el firewall (permitir solo en redes privadas).
- [ ] Desde el teléfono, en la misma Wi‑Fi, escanear el QR y abrir la página.
- [ ] Enviar una foto: Dynotch pide confirmación y la guarda en la carpeta elegida.
- [ ] Enviar un archivo del PC al teléfono y descargarlo.
- [ ] Al cerrar la ventana, el enlace deja de funcionar.

## 4. Descargas del navegador
- [ ] Con música sonando, iniciar una descarga: aparece brevemente el aviso de inicio y la música vuelve a la isla.
- [ ] Al terminar aparece el aviso de completado (8 s) y "Abrir" / "Mostrar en carpeta" funcionan.
- [ ] Cancelar una descarga la quita de la isla.

## 5. Instalador
- [ ] Ejecutar `Dynotch-Setup-<versión>-x64.exe`: SmartScreen avisa (sin firma) → "Más información" → "Ejecutar".
- [ ] Instalar: la isla se abre sola; aparece en el menú Inicio y en "Aplicaciones instaladas".
- [ ] Con la extensión del navegador conectada, abrir Dynotch instalado y comprobar que la extensión sigue conectando.
- [ ] Ejecutar el instalador otra vez con Dynotch abierto: se cierra, se actualiza y se vuelve a abrir.
- [ ] Desinstalar desde "Aplicaciones instaladas" sin marcar "Borrar datos": tu configuración sigue ahí al reinstalar.
- [ ] (En un PC sin .NET) instalar y abrir: funciona sin instalar nada más.

## 6. Temporizadores (§27)
- [ ] Ctrl+Alt+T abre la página de temporizadores; "5 min" inicia una cuenta atrás y la cápsula muestra el tiempo.
- [ ] Con música sonando, el tiempo sigue visible a la derecha del título de la canción.
- [ ] Al terminar suena la alarma elegida, sale la notificación de Windows y "Descartar" corta el sonido.
- [ ] Pomodoro: tras la concentración empieza el descanso (o espera a "Siguiente fase" si el inicio automático está desactivado).
- [ ] Una alarma para dentro de unos minutos suena a su hora; cerrar y abrir Dynotch antes no la pierde.

## 7. Centro de control (§18, §19, §30)
- [ ] El volumen del panel coincide con el de Windows; moverlo cambia el sonido y no abre la cápsula de volumen.
- [ ] Con las teclas de volumen, la cápsula muestra el nivel un momento.
- [ ] Cambiar la salida (altavoces ↔ auriculares) desde el panel cambia por dónde suena.
- [ ] El brillo mueve el de los monitores (DDC/CI activado en el menú del monitor).
- [ ] Modo oscuro cambia el tema de Windows y de las apps.
- [ ] Wi‑Fi y Bluetooth se encienden y apagan (o se abre su configuración si Windows no lo permite).
- [ ] Micrófono silencia y quita el silencio; Captura abre la herramienta de recorte.
- [ ] Bloquear y suspender funcionan; Apagar/Reiniciar/Cerrar sesión preguntan antes (y no lo hacen al cancelar).

## 7b. Indicadores de privacidad (§16)
- [ ] Al abrir la cámara (app Cámara, Teams, Meet en el navegador) aparece el punto verde y la isla se abre un momento con el nombre de la app.
- [ ] Al hablar en Discord/Zoom aparece el punto naranja; al colgar desaparece en un segundo o menos.
- [ ] En el panel, la píldora sustituye a la fecha; al pulsarla lista las apps y "desde las…", y el enlace abre la privacidad.
- [ ] Si una app se cierra de golpe mientras usa la cámara, el punto desaparece igualmente.
- [ ] Ajustes → Privacidad: desactivar los indicadores los quita; desactivar el aviso deja los puntos sin abrir la isla.

## 7c. Bluetooth (§17)
- [ ] Con el Bluetooth encendido, al conectar los auriculares la isla dice "… conectado" con su batería (si Windows la muestra en Configuración).
- [ ] Al desconectarlos aparece "… desconectado" un momento, sin abrir la isla.
- [ ] En el centro de control aparece una pastilla por dispositivo conectado con su batería; pulsarla abre la configuración de Bluetooth.
- [ ] Con la batería por debajo del umbral (Ajustes → Bluetooth), avisa una sola vez.
- [ ] Los Joy‑Con se muestran con icono de mando.

## 7d. Tareas, notas y accesos rápidos (§25, §26, §29)
- [ ] Panel → botón de lista: crear una tarea con Intro, marcarla como hecha y verla en Completadas.
- [ ] Editar una tarea (prioridad, fecha, recordatorio en 2 minutos): a su hora la isla se abre y llega un aviso de Windows; pulsarlo abre las tareas.
- [ ] Notas: crear, escribir, cambiar color, fijar, buscar y eliminar; cerrar Dynotch y comprobar que siguen ahí.
- [ ] Ajustes → Accesos rápidos: añadir una aplicación (con argumentos), una carpeta, un archivo y una URL; arrastrarlos para reordenar.
- [ ] Añadir los widgets Tareas, Nota y Accesos rápidos (Ajustes → Widgets) y usarlos desde el panel.

## 7e. Botones del panel
- [ ] Ajustes → Isla → Botones del panel: ocultar dos botones; aparecen en el menú ⋯ y funcionan desde ahí.
- [ ] Arrastrar un botón para cambiar el orden; el panel lo refleja al momento. "Restablecer botones" vuelve al orden de fábrica.

## 8. Recorrido general (antes de publicar una versión)
- [ ] Primer arranque limpio: la isla aparece y no hay errores en el registro.
- [ ] Con dos monitores: la isla cambia de monitor según el modo elegido y sobrevive a desconectar uno.
- [ ] Atajos globales (grabar, buscar en pantalla) funcionan y avisan si otra app los ocupa.
- [ ] Grabar 10 s con audio del sistema y micrófono; el vídeo se reproduce y la isla no aparece en él.
- [ ] Buscar en pantalla: copiar texto, abrir enlace, leer un QR.
- [ ] Cambiar de tema e idioma; los textos cambian sin reiniciar.
- [ ] Tras una hora en reposo: uso de CPU por debajo del 1 % de un núcleo.
