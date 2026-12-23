# 0067 — Pestañas con el ratón: arrastrar para ordenar, doble clic para abrir

**Estado:** aceptada · 2026-12-22 · M6

## Contexto

El usuario pidió dos gestos como los de Visual Studio Code: un doble clic en el área libre de la tira de pestañas abre
otra, y las pestañas se ordenan arrastrándolas. El ADR 0041 había dejado el arrastre fuera.

## Decisión

- **Doble clic en la parte libre de la tira:** abre una pestaña **al final** de ese lado, donde está el puntero, en la
  carpeta que ese lado muestra, y activa el lado. Ctrl/⌘+T sigue abriéndola junto a la actual.
  - Un doble clic sobre una pestaña no abre nada: son dos clics.
  - Vale el mismo tope de 64 pestañas por lado.
- **Arrastrar una pestaña la ordena dentro de su lado.** Una línea marca dónde caerá, también con la tira en varias filas.
  - Soltarla fuera de las tiras y del otro panel no mueve nada.
  - Ordenar no lista nada ni cambia la pestaña que se ve o el lado activo. El orden nuevo se guarda en el momento.
  - La × no inicia un arrastre.
- **También se arrastra al otro panel** (pedido después, el mismo día): sobre su tira cae donde marca la línea; sobre su
  lista, al final. Con una sola pestaña ese lado no tiene tira, y se resalta el panel entero.
  - Es el mismo `PanelViewModel`: llega con su historial, sus marcas y su cursor. Se muestra y su lado queda activo.
  - Si era la visible, en su lado se ve la siguiente. La última pestaña de un lado no sale de él.
- **El arrastre es del puntero, no del sistema** (`DoDragDropAsync`), como el de los favoritos (ADR 0056): una pestaña no
  sale de la ventana.
- **Se mueve al soltar, no durante el arrastre:** mover el elemento puede recrear su botón, que tiene capturado el puntero.

## Verificación

`TabsWindowTests`, con el ratón real de Avalonia headless: arrastrar al final y al principio, soltar en el mismo sitio y
fuera de la tira, el clic posterior, el orden guardado, el doble clic en la parte libre del lado no activo y el doble clic
sobre una pestaña; y pasar una al otro panel, sobre la lista y sobre la tira. Las marcas se revisaron en las capturas
`tabs-dragging` y `tabs-dragging-across`.

## Consecuencias

- La tira sigue oculta con una sola pestaña (ADR 0041), así que la segunda todavía se abre con Ctrl/⌘+T.
