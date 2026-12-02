# 0014 — Marcado de entradas y recarga de paneles

**Estado:** aceptada · 2026-12-02 · M3

## Contexto
Las operaciones de M3 actúan sobre varias entradas a la vez. Hasta M2 el panel tenía solo un cursor. Después de una
operación los dos paneles tienen que mostrar el disco tal como quedó, sin perder el lugar del usuario.

## Decisión

### Marcado
- El panel guarda los **nombres** marcados (ordinal), no índices: el orden y el filtro cambian los índices, el nombre no.
- **Una operación actúa sobre lo marcado o, si no hay nada marcado, sobre la fila del cursor.** `..` nunca se marca
  ni es objetivo. La selección se toma en el momento de la tecla, en el orden de la vista.
- **Nunca se actúa sobre lo que el usuario no ve.** Una marca cuya entrada deja de verse (se fue del disco, la oculta
  el filtro o el interruptor de ocultos) se descarta. Si la entrada vuelve a verse, vuelve sin marca.
- Navegar a otra carpeta borra las marcas; recargar la misma las conserva donde sus entradas siguen.
- Teclas: **Insert** marca y baja (como en otros commanders); **Shift+↓/↑** marca y mueve, porque los teclados de Mac no
  tienen Insert; **Espacio** marca sin moverse. Ninguna actúa dentro de un cuadro de texto.
- Las marcas se recortan en una pasada sobre la vista, comparando el nombre como span contra el conjunto (búsqueda
  alternativa de `HashSet`): ninguna cadena por fila, también con 100 000 entradas marcadas.
- Una fila marcada usa el color de destino (`TcTarget`) en seminegrita; el estado muestra "N seleccionados" con
  pluralización CLDR.

### Recarga
- `ReloadAsync` vuelve a listar la carpeta actual **sin entrada de historial**. El cursor queda en el nombre pedido
  (después de F7, la carpeta nueva), o si no en el mismo nombre, o si ese nombre ya no está, en la misma posición.
- Cada panel recarga **su propia** ruta actual, no la de la operación.

## Consecuencias
- El conjunto de marcas cuesta memoria proporcional a lo marcado, no a la carpeta.
- Cambiar el filtro puede quitar marcas: es intencional y lo cubre una prueba.
