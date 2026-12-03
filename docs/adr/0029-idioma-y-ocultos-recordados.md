# 0029 — El idioma y los archivos ocultos se recuerdan

**Estado:** aceptada · 2026-12-03

## Contexto

La barra tiene el selector de idioma y el interruptor de archivos ocultos. Ninguno de los dos se guardaba: al volver a
abrir la app, el idioma salía otra vez del sistema operativo y los ocultos volvían a esconderse. El ADR 0028 dejó esto
como paso siguiente, porque guardar el idioma cambia cómo se elige al arrancar (ADR 0009 §7).

## Decisión

### Idioma

- **Por defecto, la app sigue el idioma del sistema, como hasta ahora.** No guarda nada mientras el usuario no elija.
- **La primera entrada del selector es "Como el sistema".** Muestra ese texto en el idioma actual y lo traduce si el
  idioma cambia. Devuelve la app a seguir al sistema y borra la elección guardada.
- **Elegir un idioma lo guarda en `settings.json`** como nombre de cultura (`"language": "es"`), aunque sea el que ya se
  ve: elegirlo es dejar de seguir al sistema. Sin elección, el campo no se escribe.
- **Al arrancar** (`LanguageCatalogs.ForStartup`) se usa el idioma elegido si es inglés o si su catálogo existe; si no,
  el del sistema, como antes, y se registra en el log. Pasa, por ejemplo, si el usuario borró el `.po` que eligió.
- **El nombre guardado se valida en `Core`:** subetiquetas de 1 a 8 letras o dígitos ASCII, unidas por `-`, que
  empiezan con letra, con 35 caracteres como máximo. Si no cumple, se sigue al sistema y el resto del archivo se
  respeta. Además de los errores de edición, esto cierra la puerta a una ruta (`../x`), porque el nombre termina siendo
  el nombre de un archivo de catálogo.
- **No cambia lo que ya decía el ADR 0009 §7:** números, fechas, tamaños y orden siguen el formato regional del
  sistema, nunca el idioma elegido.

### Archivos ocultos

- **El interruptor se guarda al cambiar** (`"showHidden": true`).
- **Al arrancar se aplica en el constructor de `MainWindowViewModel`,** antes de que el panel izquierdo empiece a
  listar en `Main`. Así la carga temprana se hace con el filtro correcto y se aprovecha.
- **Un valor que no es booleano** (`"yes"`, `1`) deja los ocultos escondidos y respeta el resto. Para eso el documento
  lo lee como `JsonElement`.

### Común

- **Mismo archivo y mismo camino que el aspecto (ADR 0028):** escritura atómica, uniones y valores por defecto ante
  cualquier problema.
- **Guardar el mismo valor no escribe nada.** Al arrancar y al mostrar lo guardado no se toca el disco.
- **`AppSettings` gana dos propiedades opcionales** (`Language`, `ShowHidden`). El formato sigue en la versión 1: un
  archivo anterior se lee igual.

## Verificación

- **Tests de `Core`:**
  - ida y vuelta;
  - sin idioma no se escribe el campo;
  - los nombres inválidos dan el idioma del sistema y respetan el resto;
  - si `showHidden` no es booleano, los ocultos quedan escondidos y se respeta el resto.
- **Tests de `App`:**
  - qué idioma toca al arrancar;
  - el selector sigue al sistema o muestra lo guardado;
  - elegir guarda;
  - "Como el sistema" olvida la elección;
  - elegir el idioma que ya se ve también guarda;
  - la entrada del sistema se traduce con el idioma;
  - los ocultos guardados se ven desde el primer listado;
  - el interruptor guarda.
- **App real, `HOME` falso, sistema en inglés:**
  - sin archivo: `language en`;
  - `"es"`: `language es`;
  - `"../x"`: `language en`;
  - `"fr"` sin catálogo: `language en`.
- **Arranque con 100 000 archivos** (vnodes vivos, 7 corridas alternadas): mediana de 330 ms sin ocultos y 331 ms con
  ellos. La carga temprana se sigue aprovechando.

## Alternativas descartadas

- **Guardar el idioma al arrancar, aunque el usuario no haya elegido nada:** congelaría el idioma del sistema en el
  momento de la instalación.
- **Un idioma en la pantalla de Configuración en lugar de la barra:** el selector ya está a mano y cambia en caliente.
  Duplicarlo daría dos lugares para lo mismo.
- **Validar el idioma contra los catálogos disponibles en el codec:** `Core` no hace I/O, y un catálogo puede aparecer o
  desaparecer entre sesiones. Por eso se valida la forma al leer, y la existencia al arrancar.
