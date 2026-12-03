# Widgets

## Modelo
- **Registro** (`Dynotch.Core.Widgets.WidgetRegistry`): `WidgetDescriptor(TypeId, TitleKey, Glyph, Configurable)`.
  El `TypeId` se guarda en los layouts: nunca se renombra.
- **Layout** (`WidgetLayout`): `Columns` (1–3) y `Cells`; cada `WidgetCell` tiene `Span` (columnas que ocupa) y una
  lista de `WidgetInstance` (id, tipo, oculto, ajustes por instancia). Una celda con varios widgets es un carrusel.
  - 1 celda → **carrusel**; varias celdas → **cuadrícula**; varias celdas con varios widgets → **cuadrícula + carrusel**.
- Todas las operaciones devuelven un layout nuevo y pasan por `Normalize` (tipos desconocidos, ids duplicados,
  columnas y anchos fuera de rango).

## Ciclo de vida de una vista
`WidgetView` (App): `Refresh()` redibuja; `OnActivated()`/`OnDeactivated()` arrancan y detienen temporizadores o
suscripciones. El host solo activa la página visible de cada carrusel y solo con el panel abierto (spec §48).
Si la construcción falla, se muestra `ErrorWidgetView` (spec §50).

## Añadir un widget
1. Registrar el descriptor en `WidgetRegistry.CreateDefault()` (o desde el módulo de la fase correspondiente).
2. Crear la vista heredando de `WidgetView` y registrarla en `WidgetFactory`.
3. Añadir las cadenas en `tools/strings.py`.

## Widgets incluidos
| Tipo | Actualización |
|---|---|
| Reloj | cada minuto |
| Calendario | a medianoche |
| Reloj mundial (`zones` = ids IANA separados por `;`) | cada minuto |
| Batería | eventos de `PowerManager` |
| CPU, Memoria RAM, GPU, Almacenamiento, Red | muestreo (1/2/5 s) solo mientras están visibles |
| Sistema (barras de las métricas elegidas) | ídem |
| Tareas (las de hoy; marcarlas como hechas) | eventos de `TasksModule`, solo mientras está visible |
| Nota (la fijada o la más reciente; abre el editor) | eventos de `NotesModule` |
| Accesos rápidos (los ocho primeros) | eventos de `QuickLaunchModule` |
