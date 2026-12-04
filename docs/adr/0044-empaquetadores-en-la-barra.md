# 0044 — Empaquetar, desempaquetar y probar en la barra de herramientas

**Estado:** aceptada · 2026-12-04 · M6

## Contexto

Los empaquetadores (ADR 0042) solo tenían teclas: Alt+F5, Alt+F9 y Alt+Shift+F9. El usuario notó que faltaban en la
barra de herramientas (ADR 0033).

## Decisión

### Botones

- **Tres botones nuevos en un grupo propio**, entre las operaciones y Deshacer:
  - Empaquetar (Alt+F5 / ⌥F5);
  - Desempaquetar (Alt+F9 / ⌥F9);
  - Probar (Alt+Shift+F9 / ⌥⇧F9).
- **Ejecutan los mismos comandos que las teclas.** Sin nada elegido no hacen nada. Sin un módulo que empaquete, o sin
  un archivo comprimido entre lo elegido, lo dicen en un diálogo.
- **Los nombres de Empaquetar y Desempaquetar son los títulos de sus diálogos**, para que nada los diga de dos maneras.
  Probar tiene clave propia (`toolbar.button.test_archives`).
- **Íconos propios** en `Brand.axaml`, con la misma cuadrícula y estilo que los demás. Los tres usan una caja con una
  banda: una flecha entra (Empaquetar), una flecha sale (Desempaquetar) o hay una marca de verificación encima
  (Probar).
- **En `settings.json` se llaman `pack`, `unpack` y `testArchives`.** Settings muestra una casilla para cada uno.

### Botones nuevos en una configuración vieja

`buttons` lista los botones que se muestran. Una lista guardada antes de esta versión no podía nombrar los nuevos, así
que, leída tal cual, los escondería sin que el usuario lo hubiera decidido.

- **Ahora también se escribe `offered`:** todos los botones que tenía la versión que escribió el archivo.
- **Un botón que falta en `offered` es más nuevo que la lista, y se muestra.**
- **Sin `offered`, se toman los nueve botones del ADR 0033.**
- **Un botón que el usuario apaga después de habérsele ofrecido sigue apagado.**

Sirve igual para los botones que se agreguen más adelante.

### Cuando no cabe

Con quince botones, la barra con etiquetas no cabe a 1280 px junto a las opciones de vista, ni siquiera en inglés. En
español mide más.

- **Las etiquetas se quitan de a una, desde el último botón, hasta que la barra cabe.** Vuelven cuando hay espacio. El
  tooltip conserva siempre el nombre y el atajo.
- **Los anchos se toman una vez por construcción**, con todas las etiquetas a la vista, y se comparan después de cada
  pasada de layout. No hay que medir de nuevo.
- **Si ni los íconos caben (ventana angosta), la barra se recorta.** Ya no se dibuja encima de "Archivos ocultos" ni del
  selector de idioma, como pasaba antes. El botón de Settings dejaba de verse.

## Pruebas

- **Core (TDD):**
  - el defecto trae los tres;
  - el orden en que se escriben;
  - una lista sin `offered` gana los nuevos;
  - uno apagado después de ofrecido sigue apagado;
  - con un `offered` parcial solo llegan los que faltan.
- **App:**
  - el orden y los separadores con el grupo nuevo;
  - un clic real en cada botón abre su diálogo;
  - a 760 px no queda ninguna etiqueta y la barra no pasa del inicio de las opciones;
  - a 1600 px vuelven todas.
- **Captura:** `toolbar.png` a 1280 px. Probar y Deshacer quedan sin etiqueta, y el botón de Settings vuelve a verse.

## Sin verificar

- **Con pantalla real:** el cambio de etiquetas al redimensionar.
- **RTL:** el orden en que se quitan las etiquetas. Es el orden lógico, el mismo que en LTR.

## Alternativas descartadas

- **Barra que envuelve a una segunda línea:** cambia la altura de la franja y mueve los paneles. El ADR 0033 lo
  descarta.
- **Quitar todas las etiquetas a la vez:** a 1280 px en inglés faltan unos 80 px. Perder las quince etiquetas por eso es
  demasiado.
- **Encender los botones nuevos solo para quien no tiene `settings.json`:** quien ya usa la barra no se enteraría de
  que existen.
