# Setup

## Requisitos
- Windows 10 1809 (build 17763) o superior / Windows 11, x64 o ARM64.
- .NET SDK 10.0.100+ (`global.json` permite *latestFeature*).
- No hace falta Visual Studio ni instalar el runtime de Windows App SDK: la app es *self-contained* respecto a WinAppSDK.
  (Para depurar XAML cómodamente: Visual Studio 2022 17.14+ / 2026 con la carga "WinUI application development".)

## Compilar y probar
```powershell
dotnet build Dynotch.slnx                                  # x64 → src/Dynotch.App/bin/x64/Debug/...
dotnet build src/Dynotch.App -p:Platform=ARM64             # ARM64
dotnet test  Dynotch.slnx
```

## Ejecutar
```powershell
dotnet run --project src/Dynotch.App
```
Argumentos útiles en desarrollo:
- `--settings` abre la configuración al iniciar; `--settings:Island` abre una sección concreta.
- Variable `DYNOTCH_TRACE=1` (Debug): trazas detalladas de puntero/región en el log.

## Instalador (§56)
```powershell
powershell -File tools\build-installer.ps1                 # → artifacts\Dynotch-Setup-<versión>-x64.exe
powershell -File tools\build-installer.ps1 -CertificateThumbprint <huella>   # firmado (Authenticode)
```
Requisitos extra: componente **"Desarrollo para el escritorio con C++"** de Visual Studio (Native AOT). Para ARM64
(`-Arch arm64`) también **"C++ ARM64 build tools"** (no instalado en el equipo de desarrollo actual, sin verificar).

Qué hace el script: publica la app *self-contained* (no necesita .NET ni Windows App SDK en el PC de destino), con el
puente del navegador en Native AOT; la comprime y la añade al final de `Dynotch.Setup.exe` (Native AOT, ~2 MB).

Por qué no MSIX: el paquete virtualiza el registro y AppData, así que los navegadores no verían el registro de la
extensión sin capacidades restringidas; la desinstalación MSIX no puede limpiar lo que Dynotch registra, y exige un
certificado de confianza en cada PC. El instalador propio cumple el §56 sin esos costes.

### Comportamiento
| | |
|---|---|
| Instalación | Por usuario, sin administrador: `%LOCALAPPDATA%\Programs\Dynotch`, acceso en Inicio, entrada en "Aplicaciones instaladas", opción "Iniciar con Windows". Abre la isla al terminar (§57). |
| Actualización | Ejecutar un instalador nuevo encima. Cierra Dynotch de forma ordenada (evento con nombre), descomprime al lado y cambia las carpetas de golpe; si algo falla, deja la versión anterior intacta. Conserva datos y la elección de inicio. |
| Desinstalación | Desde "Aplicaciones instaladas" o `Uninstall.exe`. Quita la app, el acceso, la entrada, el inicio con Windows y el registro del navegador **de esta instalación** (una compilación de desarrollo conserva el suyo). Pregunta si borrar los datos; las grabaciones nunca se borran. |
| Asociación de archivos | No se necesita (§56 la deja opcional). |

Opciones: `--silent`, `--dir <carpeta>`, `--autostart` / `--no-autostart`, `--no-launch`, `--dry-run` (solo muestra
los diálogos, no cambia nada). Desinstalar: `Uninstall.exe --uninstall [--silent] [--remove-data]`.
Registro del instalador: `%TEMP%\Dynotch-Setup.log`.

SmartScreen avisará de "editor desconocido" mientras el instalador no esté firmado con un certificado de firma de
código reconocido.

## Datos locales
`%LOCALAPPDATA%\Dynotch\` → `dynotch.db` (configuración) y `logs\dynotch-AAAAMMDD.log` (7 días).
Borrar la carpeta restaura el estado de primer arranque.
