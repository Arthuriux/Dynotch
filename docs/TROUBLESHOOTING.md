# Solución de problemas

| Síntoma | Causa / solución |
|---|---|
| La isla no aparece | Revisa el icono de la bandeja → *Mostrar isla*. ¿Modo *Inteligente* sin actividad? Pasa el cursor por su posición. |
| No se abre una segunda vez | Instancia única: ya está ejecutándose (bandeja). |
| Rectángulo negro en lugar de cápsula | La composición DWM está desactivada (escritorio remoto antiguo / modo básico). Ver log. |
| Está en el monitor equivocado | Configuración → Isla → Monitor. |
| La configuración se reinició | El JSON guardado era inválido: se registra un WARNING y se usan valores predeterminados. |
| Diagnóstico | Configuración → Avanzado → *Abrir carpeta de registros*. En Debug, `DYNOTCH_TRACE=1` añade trazas de entrada. |
| Un atajo dice "En uso por otra app" | Otra aplicación ya registró esa combinación. Elige otra en Configuración → Atajos. |
| "No se pudo grabar" | Mira el log (`RecordingModule`). Sin espacio (<500 MB), carpeta sin permisos o codificador no disponible (drivers de GPU). |
| La grabación no tiene micrófono | Configuración de Windows → Privacidad → Micrófono → permitir apps de escritorio. Revisa el micrófono elegido en Configuración → Grabación. |
| Borde amarillo al grabar | Lo dibuja Windows para indicar la captura; no aparece en el vídeo. |
| "El reconocimiento de texto no está disponible" | Instala un idioma con OCR: Configuración de Windows → Hora e idioma → Idioma → añadir idioma (incluye reconocimiento óptico). |
| El texto reconocido tiene errores | Selecciona solo la zona del texto; elige el idioma correcto en Configuración → Búsqueda en pantalla. |
| "Ninguna app informa de lo que suena" | El reproductor no usa los controles multimedia de Windows o no hay nada reproduciéndose. Activa AudD en Configuración → Multimedia para identificar cualquier audio. |
| "El servicio de reconocimiento no respondió" | Revisa la conexión y el token de AudD (errores #900 token inválido, #901 límite sin token). Detalle en el log. |
| El teléfono no abre la página | Misma red Wi-Fi (no la de invitados, que suele aislar dispositivos). Permite Dynotch en "redes privadas" en el aviso del firewall de Windows. Si tu red es "pública", cámbiala a privada o fija un puerto y ábrelo. |
| "No se pudo iniciar la transferencia" | El PC no tiene una red local con puerta de enlace (Wi-Fi/Ethernet). |
| La extensión dice "Specified native messaging host not found" tras conectar navegadores | El navegador lleva abierto desde antes del registro y sigue en segundo plano aunque cierres las ventanas. Ciérralo desde el icono junto al reloj (o desactiva "Seguir ejecutando aplicaciones en segundo plano") y ábrelo de nuevo. |
| Las descargas no aparecen en la isla | Configuración → Navegador: paso 1 (Conectar navegadores), paso 2 (cargar la extensión) y reiniciar el navegador. El estado dice "La extensión está conectada" cuando funciona. |
| Discord: "La app de Discord no está abierta" | Abre Discord de escritorio (no la web). Dynotch reintenta cada 30 s. |
| Discord lo rechazó | Revisa Client ID/Secret y que la redirección (http://127.0.0.1) esté añadida en OAuth2 de tu aplicación. Sin aprobación de Discord, solo funciona para el dueño de la app y sus probadores. |
| El instalador muestra "Windows protegió tu PC" | Aviso de SmartScreen para ejecutables sin firma reconocida: "Más información" → "Ejecutar de todas formas". Desaparece al firmar con un certificado de firma de código. |
| "No se pudo cerrar Dynotch" al instalar | Ciérralo desde el icono de la bandeja y vuelve a ejecutar el instalador. Detalle en `%TEMP%\Dynotch-Setup.log`. |
| La extensión deja de conectar tras instalar o actualizar | Abre Dynotch una vez (vuelve a registrar el puente con la nueva ruta) y reinicia el navegador. |
| Enviar un problema | Configuración → Avanzado → Exportar diagnóstico (ZIP sin datos personales). |
