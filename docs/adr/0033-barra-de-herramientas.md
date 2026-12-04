# 0033 — Barra de herramientas configurable, oculta por defecto

**Estado:** aceptada · 2026-12-03 · M6 · ampliada por [0044](0044-empaquetadores-en-la-barra.md) (tres botones más, `offered`, etiquetas que se quitan sin espacio)

## Contexto

El usuario pidió una barra de herramientas "bonita", con al menos las operaciones básicas, configurable y que se pueda
esconder. Si afecta el rendimiento, debe empezar oculta.

## Decisión

### Botones

Nueve, en un orden fijo y en tres grupos separados por una línea fina:

| Grupo | Botones | Atajo que muestra el tooltip |
|---|---|---|
| Navegación (panel activo) | Atrás, Adelante, Subir, Recargar | Alt+← / ⌥←, Alt+→ / ⌥→, Backspace / ⌫, Ctrl+R / ⌘R |
| Operaciones | Copiar, Mover, Nueva carpeta, Borrar | F5, F6, F7, F8 |
| | Deshacer | Ctrl+Z / ⌘Z |

- **Recargar es nuevo**, también con teclado: **Ctrl+R** (⌘R en macOS).
- **Los botones ejecutan los mismos comandos que las teclas.** Nunca toman el foco.
  - Tras un clic, el botón espera a que el comando termine y solo entonces devuelve el teclado a las filas del panel
    activo, como las teclas de función.
  - Mientras tanto, la pregunta que abre el comando (el nombre de la carpeta nueva, el destino) conserva el teclado.
    Devolverlo antes de que el comando termine se lo quitaba.
- **Deshacer se atenúa cuando no hay nada que deshacer** (`OperationsViewModel.CanUndo`).
- **Los nombres de las operaciones son los de las teclas de función** (`fkeys.*`), para que nada diga "Copiar" de dos
  maneras. Los atajos no se traducen (invariante 11).
- **Íconos propios** en `Brand.axaml`: formas rellenas en la cuadrícula de 24 de los demás glifos, con huecos
  par-impar, en el color de acento. Sin dependencia ni licencia nueva. Atrás y Adelante siguen el sentido de lectura:
  en RTL se reflejan con la ventana.
- **Va en la franja superior**, al inicio, con las opciones de vista al final, en columnas para que RTL las refleje.

### Configuración

En `settings.json`:

```json
"toolbar": {
  "visible": false,
  "labels": true,
  "buttons": ["back", "forward", "up", "refresh", "copy", "move", "newFolder", "delete", "undo"]
}
```

- **`buttons` elige cuáles se muestran, no el orden.** El orden es fijo, para que la barra siempre se lea igual.
- **Un nombre desconocido se descarta** (un botón de una versión más nueva, un error al escribirlo) y el resto se
  conserva. Una lista vacía no muestra ningún botón. Un valor que no sea lista toma el defecto.
- **En Settings:** "Mostrar la barra de herramientas", "Mostrar etiquetas" y una casilla por botón. Los cambios se
  aplican al instante.
- **Clic derecho en la franja superior:** "Ocultar la barra de herramientas" o "Mostrar la barra de herramientas", y
  "Personalizar la barra…", que abre Settings.

### Rendimiento: oculta por defecto y construida después del primer cuadro

Medido en la carpeta de 100 000 archivos con vnodes vivos (el mejor caso), con el mismo binario y alternando
`settings.json`. Mediana de 11 corridas intercaladas:

| Tanda | Barra | Construida | Primer cuadro | Mínimo |
|---|---|---|---:|---:|
| 1 | Oculta | — | 330.8 ms | 317.0 ms |
| 1 | Visible | con la ventana | 339.9 ms | 325.9 ms |
| 2 | Oculta | — | 335.2 ms | 329.5 ms |
| 2 | Visible | después del primer cuadro | 338.7 ms | 317.3 ms |

Cada tanda compara sus dos filas; entre tandas la máquina no estaba en el mismo estado.

- **Visible y construida con la ventana, costaba unos 9 ms del primer cuadro.**
- **Por eso empieza oculta**, como pidió el usuario. Oculta no se construye nada: ni botones ni glifos.
- **Cuando se activa, se construye después del primer cuadro.** Así la diferencia queda dentro del ruido. La franja
  ya tiene la altura del selector de idioma, así que la barra la llena sin mover los paneles; una prueba lo comprueba.

## Pruebas

- **Core (TDD):** el codec de `toolbar`.
- **App:**
  - oculta no construye nada;
  - el orden y los separadores, sin grupos vacíos;
  - sin etiquetas no hay texto;
  - la franja no cambia de altura;
  - Settings aplica los cambios al instante;
  - con clics reales (puntero abajo y arriba):
    - Subir actúa sobre el panel activo y el teclado vuelve a las filas;
    - Nueva carpeta deja el teclado en su pregunta, se escribe el nombre, se crea la carpeta y el teclado vuelve a las
      filas;
  - Deshacer atenuado;
  - Ctrl/⌘+R;
  - el menú de la franja.
- **Capturas** (`TEKIUM_SNAPSHOT_DIR`): `toolbar.png` y `settings.png`.

## Sin verificar

- **Con una pantalla real:** el hover. Las pruebas hacen clics de puntero en una ventana sin pantalla.
- **RTL:** el reflejo de Atrás y Adelante y el orden de los grupos.

## Alternativas descartadas

- **Un conjunto de íconos externo** (Material, Lucide): otra licencia que distribuir, y los de trazo no encajan con
  `PathIcon`, que rellena.
- **Orden configurable:** más interfaz en Settings para poco beneficio. El orden fijo hace que la barra se lea igual en
  todas las máquinas.
- **Visible por defecto, construida después del primer cuadro:** ya no cuesta en el arranque, pero el usuario pidió
  que, si afectaba el rendimiento, empezara oculta, y sí lo afectaba. Cambiar el defecto es una línea
  (`ToolbarSettings.Default`) si lo decide.
