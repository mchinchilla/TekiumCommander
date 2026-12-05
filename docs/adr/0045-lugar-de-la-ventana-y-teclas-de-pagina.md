# 0045 — La ventana recuerda su lugar; RePág, AvPág, Inicio y Fin mueven el cursor

**Estado:** aceptada · 2026-12-04 · M6

## Contexto

El usuario notó dos cosas al usar la app:

- **Las teclas de página no movían el cursor.** Con un archivo seleccionado, RePág y AvPág desplazaban la lista, pero
  el cursor seguía en el archivo anterior. La siguiente flecha volvía a la página donde estaba. Esas teclas las atendía
  el `ScrollViewer` del `ListBox`, que solo desplaza la vista. Inicio y Fin pasan a atenderse igual, para que no
  dependan de lo que haga el control.
- **La ventana se abría siempre en el centro, a 1280 × 800.** Los directorios de trabajo ya se guardaban con las
  pestañas (ADR 0041); faltaban la posición y el tamaño.

## Decisión

### Teclas de página

- **RePág, AvPág, Inicio y Fin las atiende la ventana**, en el mapa de teclado de `MainWindow` (fase túnel), como las
  demás teclas de las filas. En un cuadro de texto siguen siendo del cuadro.
- **Una página son las filas que caben en ese momento, menos una** que queda a la vista. El alto de la fila se lee de una
  fila ya dibujada, porque cambia con la densidad.
- **Inicio va a la primera fila y Fin a la última.**
- **Después de cada una, el cursor toma el teclado** (`FocusRows`), y la siguiente flecha sigue desde ahí.

### Lugar de la ventana

- **`settings.json` guarda `window`:** `x` e `y` en píxeles de pantalla, `width` y `height` en unidades independientes
  del dispositivo, y `maximized`. Cada valor se guarda en la unidad en que Avalonia lo recibe, sin convertirlo: mezclar
  escalas entre monitores es donde se pierde precisión.
- **Se guarda el lugar normal, aunque la ventana se cierre maximizada.** Al salir de maximizada vuelve a ese lugar.
  Minimizada nunca se guarda, porque la app volvería a abrirse escondida.
- **La ventana anota su lugar en memoria mientras se mueve, y solo se escribe al cerrar** o antes de reiniciar para
  instalar una actualización (`SaveSession`). Escribir el archivo en cada movimiento no tiene sentido.
- **La anotación espera a que el sistema termine** (prioridad `Background`), por precaución: si la ventana avisa que se
  movió antes de avisar que se maximizó, el lugar maximizado se anotaría como el normal. Probado en Windows 11: al
  cerrar maximizada se guarda el lugar normal, no el maximizado.
- **Al abrir, el lugar guardado solo se usa si alguna pantalla muestra al menos 120 unidades de la franja del título.**
  Si se desconectó el monitor donde estaba, la ventana se abre donde se abriría la primera vez. Nunca se abre más chica
  que su mínimo.
- **Lectura por campo:** si a `window` le falta un número, o tiene uno de otro tipo, uno fraccionario en la posición o uno
  fuera de lo que una pantalla puede tener (±100 000), no hay lugar y el resto del archivo se conserva.
- **Una corrida de medición** (`TEKIUM_EXIT_AFTER_FIRST_RENDER`) no toca el lugar guardado, igual que las pestañas.

## Consecuencias

- La primera vez, o sin un lugar alcanzable, la ventana se abre como antes.
- El lugar se aplica en el constructor, antes de mostrar la ventana: no se ve un salto.
- No se guarda en qué monitor estaba más allá de su posición: si las pantallas cambian de orden, cuenta la posición.
