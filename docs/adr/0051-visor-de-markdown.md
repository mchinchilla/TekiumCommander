# 0051 — Visor de Markdown

**Estado:** aceptada · 2026-12-06 · M6

## Contexto

F3 sobre un `.md` mostraba el texto fuente: el visor de texto lo reclama por su nombre (confianza 60, ADR 0035). El
usuario pidió un visor de Markdown, como plugin igual que los demás visores.

Había dos caminos:

- **Un modelo y una vista nuevos** para Markdown: otro caso de `OpenViewResult`, contrato nuevo y otra ventana.
- **Reusar `RichDocument`** (ADR 0038): el modelo del visor de Word ya tiene títulos de seis niveles, negrita,
  cursiva, tachado, monoespaciado, vínculos, listas con marcador y nivel, tablas con bordes e imágenes codificadas.

Markdown no pide nada que ese modelo no tenga, así que se eligió el segundo: **no cambia el contrato ni la app.**

## Decisión

### 1. Un plugin que entrega `RichTextView`

- **Plugin nuevo:** `plugins/Tekium.Commander.Plugin.MarkdownViewer` (`tekium.viewer.markdown`, carpeta
  `markdown-viewer`).
- **Lee el archivo entero por el proveedor**, así funciona igual en disco, dentro de un `.zip` o por SFTP. Lo convierte
  en un `RichDocument` (`FormatName` "Markdown") de datos planos. Al terminar de abrir, el documento es de la app:
  descargar el plugin no cierra la ventana y su contexto se recolecta. Una prueba lo verifica.
- **Analizador: Markdig 1.6.0** (BSD-2-Clause). Su versión para net10.0:
  - no tiene dependencias y declara `IsTrimmable` e `IsAotCompatible`;
  - por eso los analizadores de recorte no se quejan; no se revisó su código fuente en busca de reflexión;
  - pesa unos 500 KB, en `plugins/markdown-viewer/`, con su licencia en `licenses/Markdig-BSD-2.txt`.

  Escribir un analizador de CommonMark propio no se justificaba: las reglas de énfasis y de listas son el grueso de la
  especificación, y Markdig la cumple.
- **Solo las extensiones que se dibujan:** tablas de GitHub, tachado (`~~`), listas de tareas, vínculos sueltos
  (`https://…`), alertas (`> [!NOTE]`) y front matter YAML. Otra sintaxis queda como texto. El subíndice y el
  superíndice con `~` y `^` no se activan: cambiarían el sentido de textos comunes.
- **El conjunto de Markdig se arma en el primer uso**, no al registrar el plugin. Así, cargar el plugin al arrancar no
  carga Markdig.

### 2. Reconocerlo

- **Confianza 70.** Supera el 60 del visor de texto para un nombre conocido y queda por debajo de una firma (90). Se
  agrega a la escala del ADR 0035.
- **Por nombre y contenido:** `.md`, `.markdown`, `.mdown`, `.mkd`, `.mkdn`, `.mdwn`, `.mdtxt` y `.mdtext`, y la
  cabeza no tiene bytes cero (salvo UTF-16 con su BOM).
- **`.mdx` no**, porque es JSX con Markdown y lo sigue mostrando el visor de texto.
- **Hasta 4 MiB.** Un archivo mayor no lo reclama este visor, y lo abre el de texto. Ver «Rendimiento».
- **Codificación:**
  - UTF-8 y UTF-16 por su BOM;
  - sin BOM, UTF-8 si es válido;
  - si no, Windows-1252, como el visor de texto.

### 3. De Markdown al modelo

| Markdown | En el documento |
|---|---|
| `#` a `######` | Párrafo con `HeadingLevel`, en negrita (la app solo cambia el tamaño) |
| `**`, `*`, `~~`, `` ` `` | Negrita, cursiva, tachado, monoespaciado |
| Vínculo y vínculo suelto | El texto con `Link`: la app lo pinta azul y subrayado y no lo abre, así que una ruta relativa o un esquema raro no son un riesgo |
| Salto suave / duro (dos espacios, `\`) | Espacio / salto de línea |
| Lista | `ListMarker` numerado desde su inicio (`3.`, `4)`) o viñeta por nivel (•, ◦, ▪), y `ListLevel`. Los párrafos siguientes del mismo ítem van sin marcador, con la misma sangría |
| Tarea `- [x]` | Marcador ☑ o ☐ |
| Cita `>` | Párrafos en gris con una barra (▎) como marcador; anidada, un nivel más |
| Alerta `> [!NOTE]` | Cita encabezada por su tipo en negrita, tal como lo escribió el documento: son palabras del documento, no de la app (invariante 8) |
| Bloque de código y front matter | Tabla de una celda con borde y texto monoespaciado. Un bloque largo va en tramos de 100 líneas, cada uno una tabla propia; ver «Rendimiento» |
| Tabla | Tabla con bordes; el encabezado en negrita; la alineación de cada columna (`:--`, `:-:`, `--:`) en sus párrafos |
| `---` | Una raya centrada en gris |
| HTML | Su texto sin etiquetas (ver abajo) |
| Imagen | Ver abajo |
| Cualquier otro nodo | Su texto tal como está en el archivo: nunca se descarta en silencio |

- **Dirección:** Markdown no la indica. Un párrafo cuya primera letra es hebrea o árabe se lee de derecha a izquierda,
  como hace GitHub con `dir="auto"`.
- **HTML:** el visor no es un navegador.
  - Un comentario no dice nada.
  - `<br>` y las etiquetas de bloque (`p`, `div`, `li`…) parten la línea. Un salto de línea en el HTML fuente es un
    espacio, como en un navegador.
  - De `<img>` se muestra su `alt`. Las entidades se decodifican.
  - Un bloque que abre con `<h1>`…`<h6>` es un título, y con `align="center"`, centrado. Así se ven bien los README
    de GitHub, que abren con un logo, un título centrado y una fila de insignias.
  - El formato dentro de un bloque HTML (`<b>`, `<strong>`) se pierde.

### 4. Imágenes

- **Solo de al lado del documento, por el mismo proveedor.** Una ruta relativa (`img/logo.png`, `../a.png`) se
  resuelve contra la carpeta del documento: en disco, dentro del `.zip` o en el servidor.
- **Nunca se lee la web.** No se resuelven:
  - direcciones con esquema (`https:`, `data:`);
  - rutas absolutas;
  - rutas que suben más allá de la raíz.
- **Se pregunta antes de leer (`StatAsync`).** Lo que no es un archivo, o pesa más que lo que queda de cota, no se
  lee: con `..` un documento puede nombrar cualquier archivo, y un video de 2 GB llamado `.png` no debe leerse para
  descubrirlo. Lo leído cuenta para la cota total aunque resulte no ser una imagen.
- **Las mismas cotas del visor de Word:**
  - 32 MiB por imagen y 128 MiB entre todas;
  - se prueban a lo sumo 256 direcciones distintas;
  - el tamaño en píxeles sale de la cabecera, leída con `PictureHeader`, que se compila también en este plugin;
  - un píxel es ¾ de punto: la imagen se ve a su tamaño, o más angosta si la página lo es.
- **Una imagen que no se muestra no es un error:**
  - el archivo no está, o es SVG, o pasa el límite;
  - o es de la web (las insignias);
  - en esos casos el documento muestra su descripción (`![CI](…)` → «CI»).
- **Una imagen dentro de un párrafo lo parte:** el texto anterior, la imagen y el texto que sigue. El modelo pone las
  imágenes como bloques.

### 5. Lo que podía tumbar la app

- **Anidamiento de bloques.** Markdig lo corta: con 50 000 `>` o `[` lanza `ArgumentException` («depth limit
  exceeded»), no desborda la pila. Se atrapa solo alrededor de `Markdown.Parse`. Es la misma frontera que tienen el
  lector de ZIP y el de XML en el ADR 0038.
  - Ese documento **se muestra igual, como texto fuente** en tramos monoespaciados: antes de este visor se abría
    como texto, y un visor nuevo no debe dejar de abrir un archivo que antes se abría.
- **Anidamiento de énfasis.** Markdig no lo limita: 50 000 `*` a cada lado dan 25 000 niveles. Por eso los nodos en
  línea se recorren con una pila explícita, sin recursión, igual que la búsqueda de imágenes. Los bloques se recorren
  recursivamente hasta 64 niveles; pasado eso, se muestran como texto fuente. Las dos cosas tienen pruebas.
- **Ninguna lista del plugin queda en la app.** Una expresión de colección (`[a, b]`) asignada a un `IReadOnlyList<T>`
  hace que el compilador emita un tipo propio (`<>z__ReadOnlySingleElementList<T>`) en el ensamblado del plugin. Una
  sola instancia en el documento retiene el contexto del plugin después de descargarlo. La prueba de descarga lo
  detectó. Ahora se usan arreglos, y una prueba verifica que el plugin no define tipos `<>z__`.
  - Ningún otro visor los tiene.
  - El plugin de SFTP sí, pero solo en sus tipos internos (claves, conexión), que no pasan a la app.

## Rendimiento

Medido con Markdig en esta Mac, con un programa de un solo archivo (`dotnet run`), sin el resto de la app:

| Entrada | Analizar |
|---|---:|
| 4 MB de Markdown realista (títulos, listas, tablas, código) | 0,85 s |
| 1 MB de listas con un nivel más de sangría por línea | 1,1 s, y luego `ArgumentException` |
| 2 MB del mismo caso | 3,1 s |
| 25 MB del mismo caso | 286 s |

Una tabla grande no es problema: 1,3 MB de tabla (30 000 filas) en 0,19 s, y 5,4 MB en 0,58 s, sin excepción.

El caso armado crece al cuadrado. Con el tope de 4 MiB, el peor caso queda en unos 12 s de un hilo del pool
(estimado por la curva, no medido), y no congela la ventana. Un `.md` real de más de 4 MiB es raro, y lo abre el visor de texto.

**Bloques de código largos.** La app agrupa las filas de una tabla de a 20 por elemento de su lista virtualizada
(ADR 0038 §4). Con un bloque de 10 000 líneas en filas de 100, cada elemento tenía 2000 líneas. Medido en la ventana
real, en Debug y sin pantalla:

| Un bloque de 10 000 líneas | Primer cuadro | Ir al final (Fin) | Líneas construidas |
|---|---:|---:|---:|
| Una tabla, filas de 100 líneas | 480 ms | 370 ms | 2000 |
| Una tabla de una fila por cada 100 líneas | 49 ms | 26 ms | 100 |

Por eso cada tramo es una tabla propia. El costo es una pequeña separación entre tramos cada 100 líneas. Una prueba
verifica que nunca se construye el bloque entero.

## Verificación

- Abren sin error los 51 ADR (este incluido), `PLAN.md`, `CLAUDE.md` y los dos README del repositorio. Una prueba los recorre.
- Se comparó a ojo la captura de `README.md` con cómo lo muestra GitHub:
  - coinciden el título centrado, la fila de insignias (como texto), las tablas, el código en línea y los vínculos;
  - no coincide la negrita dentro del HTML del encabezado.

## Consecuencias

- **Sin cambio de contrato** (sigue 0.14) **ni de la app.** Lo que se mejore en el visor de documentos lo reciben Word
  y Markdown a la vez.
- **F3 sobre un `.md` ya no muestra el texto fuente.** Para verlo hace falta otro visor o abrirlo con su aplicación
  (Enter). Elegir el visor a mano queda pendiente para todos los formatos.
- **No se ve:**
  - el resaltado de sintaxis del código;
  - las notas al pie (quedan como `[^1]`);
  - las fórmulas;
  - los diagramas (Mermaid);
  - las imágenes de la web y las SVG;
  - el formato dentro de un bloque HTML.
- **Los vínculos no se abren:** el visor de documentos no lo hace para ningún formato.
