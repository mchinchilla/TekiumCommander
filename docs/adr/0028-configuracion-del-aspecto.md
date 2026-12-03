# 0028 — Configuración del aspecto: material, esquinas y densidad

**Estado:** aceptada · 2026-12-03

## Contexto

El ADR 0027 dejó un aspecto por defecto que no cuesta rendimiento y aplazó lo que sí cuesta. El usuario lo pidió así:
"dejar las opciones en Settings de hacerlo transparente o acrílico, bordes redondeados, etc. si el usuario quiere verlo
más bonito". Hasta ahora la app no guardaba ninguna preferencia del usuario.

## Decisión

### Qué se puede elegir

| Opción | Valores | Por defecto |
|---|---|---|
| Ventana (material) | sólida, translúcida, desenfocada | sólida |
| Esquinas | redondeadas, rectas | redondeadas |
| Filas | compactas (20 px), normales (22 px), holgadas (26 px) | normales |

- **Los valores por defecto son exactamente el aspecto del ADR 0027.** Sin archivo de configuración, la ventana no
  sobrescribe ningún recurso (un test lo comprueba), y `AppearanceTests` no cambió.
- **El idioma y los archivos ocultos siguen en la barra y no se guardan.** Guardar el idioma cambia cómo se elige al
  arrancar (ADR 0009). Queda como paso siguiente, con su propia decisión.

### Dónde se guarda

- **En `<datos>/settings.json`,** nunca junto al ejecutable (ADR 0025 §2). Es JSON legible, con los nombres de los
  valores en inglés. Son claves de configuración y no se traducen (invariante 11):

  ```json
  { "version": 1, "appearance": { "material": "blurred", "corners": "square", "density": "compact" } }
  ```

- **Un valor desconocido cuesta solo ese valor.** Puede venir de una versión más nueva o de un error al editar: se usa
  su valor por defecto y el resto se respeta. También se aceptan mayúsculas, comentarios y campos de más.
- **El JSON se lee con un `JsonSerializerContext`** (invariante 1). Los valores son cadenas, no enums: así un valor
  desconocido no invalida todo el archivo.
- **Leer da una union** (invariantes 3 y 14):
  - el archivo leído;
  - `SettingsMissing`: no hay archivo;
  - `SettingsUnreadable`: hay archivo, pero no se puede leer;
  - `SettingsMalformed`: el archivo no es JSON válido.

  Las tres últimas dan los valores por defecto, y solo las dos últimas se registran en el log.
- **Escribir también da una union:** `SettingsSaved` o `SettingsNotSaved`.
  - Si no se pudo guardar, la pantalla lo dice y la elección dura hasta cerrar la app.
- **La escritura no puede dejar medio archivo.** Se escribe en `settings.json.tmp` junto al archivo y se renombra
  encima.
- **Un archivo mal formado se aparta como `settings.json.bad`** la primera vez que el usuario cambia algo: su edición a
  mano no se pierde.
- **La ruta habitual al arrancar es que no haya archivo.** Eso se resuelve consultando si existe, sin lanzar una
  excepción, antes del primer cuadro.
- **El modelo y el codec viven en `Core`** (TDD, sin I/O). El archivo vive en `App`.

### Cómo se aplica

- **Se aplica antes del primer cuadro:** la ventana nunca aparece con otro aspecto y luego cambia.
- **Cada ventana sobrescribe los recursos de marca en su propio diccionario:**
  - `TcPanelRadius`, `TcRowRadius`, `ControlCornerRadius` y `OverlayCornerRadius`;
  - `TcRowHeight` y `TcRowPadding`;
  - las capas `TcPanelBrush` y `TcChipBrush`.

  Los estilos los leen con `DynamicResource`, así que un cambio se ve al instante. Los controles de Fluent leen sus
  radios del mismo modo, así que las esquinas rectas llegan también a las cajas de texto y los botones (lo comprueba un
  test).
- **Los diálogos copian las esquinas de su dueña.** La configuración las aplica también a su propia ventana mientras
  está abierta.
- **El material se pide al sistema** (`TransparencyLevelHint`): `Transparent` para la translúcida, y `AcrylicBlur` o
  `Blur` para la desenfocada.
  - **Las capas se vuelven traslúcidas solo cuando el sistema lo concede** (`ActualTransparencyLevel`). Si lo niega,
    la ventana queda sólida, igual que antes, y la pantalla lo avisa.
  - **Al arrancar con ventana sólida no se pide nada.**
  - **Proporciones:**

    | Material | Fondo de la ventana | Paneles, franjas y teclas |
    |---|---:|---:|
    | Translúcida | 80 % | 88 % |
    | Desenfocada | 50 % | 55 % |

    Sin desenfoque, lo de atrás pelea con el texto. Por eso la translúcida deja pasar poco.
  - **Los diálogos y la configuración son siempre sólidos.**
- **La línea de arranque** (`TEKIUM_EXIT_AFTER_FIRST_RENDER`) dice ahora `window <nivel concedido>`.

### La pantalla

- **Cómo se abre:** con el botón de la barra o con Ctrl+, (Cmd+, en macOS). Es modal sobre la ventana principal.
- **Al abrir y cerrar:** abre con el foco en la primera opción, y Esc o Enter la cierran. Al cerrar, el teclado vuelve a
  la fila del cursor.
- **Tecla de apertura:** no inicia una búsqueda al teclear.
- **Sin botón Aplicar:** cada cambio se aplica y se guarda al momento.
- **Textos:** todos salen del catálogo (`settings.*`, en `en.po` y `es.po`) y cambian si se cambia el idioma con la
  pantalla abierta.
- **Diseño:** neutro en dirección; las capturas en RTL se revisaron.
- **Preguntas encima de la pantalla:** una pregunta de una operación puede aparecer con la configuración abierta. Al
  cerrarla, el teclado vuelve a la configuración.

### Un error que ya existía, corregido

Cuando un listado terminaba detrás de un diálogo (se completaba un listado que empezó solo con nombres, o cargaba el
otro panel), le devolvía el foco a la fila. El teclado se iba del diálogo a la ventana de atrás, y Esc ya no lo cerraba.
Ahora el panel no toma el foco mientras su ventana tenga otra ventana abierta encima. Cuando la ventana principal se
vuelve a activar, la fila del cursor recupera el teclado si no lo tiene ninguna caja de texto ni la propia fila. Esto
cubre lo que se abre sin pasar por el teclado: los botones de función, las preguntas de los módulos y la de cerrar con
una operación en marcha.

## Rendimiento

Medido en Release en esta Mac, con un `HOME` falso para no leer la carpeta real. El directorio de 100 000 archivos
tenía vnodes vivos: es el mejor caso. Corridas alternadas, en medianas:

| Caso | Primer cuadro | Navegar |
|---|---:|---:|
| Commit anterior, sin archivo | 324 ms | 94,3 ms |
| Este cambio, sin archivo | 325 ms | 94,3 ms |
| Sin archivo / archivo con "sólida" (9 corridas) | 329 / 327 ms | — |
| Translúcida (concedida: `Transparent`) | 339 ms | 98,3 ms |
| Desenfocada (concedida: `AcrylicBlur`) | 336 ms | 96,0 ms |

- **Por defecto no cuesta nada.** Pasar a `DynamicResource` y leer el archivo no se distinguen del ruido.
- **Los materiales cuestan, como mucho, ~10 ms al arrancar,** dentro del ruido de estas corridas. El presupuesto es de
  400 ms.
- **Lo que no se midió:** el costo por cuadro del compositor del sistema, que es lo que de verdad se paga con
  transparencia y desenfoque. Por eso la pantalla lo advierte y el material no viene activado.

## Verificación

- **macOS, solo al arrancar con un archivo guardado:** se lanzó la app real con cada material y se capturó la pantalla.
  El sistema concedió `Transparent` y `AcrylicBlur`.
  - **Cambiar de material con la app abierta, el botón y Cmd+, solo se probaron en los tests headless,** no en la app
    real.
  - **Desenfocada:** sobre una ventana oscura se ve el escritorio desenfocado y el texto se lee bien. Sobre una
    ventana blanca, la app se vuelve gris: el texto principal se lee bien, pero las etiquetas apagadas (encabezados,
    extensiones, la línea de estado) pierden contraste.
  - **Translúcida:** el texto de la ventana de atrás se sigue leyendo, tenue, bajo las filas, con 72 % y también con
    88 % en los paneles. Es lo propio de una transparencia sin desenfoque. Subirla más dejaría la opción sin efecto.
    Queda al 88 %, y para una ventana bonita se recomienda la desenfocada.
- **Windows y Linux: sin verificar.**
  - En Windows se espera acrílico; Mica no se pide.
  - En Linux depende del compositor; sin compositor, la app queda sólida y lo avisa.
- **En los tests,** la plataforma headless no concede transparencia, y se comprueba ese camino: ventana sólida y un
  aviso que sigue a cada cambio (aparece al pedir un material y desaparece al volver a sólida).

## Alternativas descartadas

- **Leer la configuración después del primer cuadro:** se vería un destello del aspecto por defecto.
- **Estilos por clase en la ventana** (`Window.square …`): más selectores en cada fila, y no llegan a los radios de
  Fluent, que se leen como recursos.
- **Sobrescribir los recursos en la aplicación:** sería global, con lo que los tests se contaminarían entre sí.
- **Enums directamente en el JSON:** un valor desconocido haría fallar el archivo entero.
- **Un botón Aplicar:** es un paso más, y la vista previa ya está en la ventana de atrás.
