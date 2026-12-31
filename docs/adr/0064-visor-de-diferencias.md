# 0064 — Visor de diferencias de texto: Ctrl+Mayús+D sobre dos archivos de texto distintos los muestra lado a lado

**Estado:** aceptada · 2026-12-12 · fuera de los hitos · el usuario confirmó el 2026-12-12 que la ventana reemplace al
diálogo cuando los dos archivos son texto, y las teclas F8 / Mayús+F8 y Alt+↓ / Alt+↑

## Contexto

Es el tercer paso de lo acordado con el usuario (ADR 0062): la comparación binaria, la de directorios (ADR 0063) y por
último un visor de diferencias de texto, de solo lectura, como el «Comparar por contenido» de Total Commander cuando
los dos archivos son texto. La comparación binaria solo dice desde qué byte difieren dos archivos; con dos versiones de
un archivo de código o de configuración, lo útil es ver qué líneas cambiaron.

`CLAUDE.md` deja fuera del núcleo el editor de texto y la sincronización de carpetas. Un visor de solo lectura cae del
lado de los visores (ADR 0035), que se adelantaron por pedido del usuario.

## Decisión

### 1. Se entra por Ctrl+Mayús+D, sin atajo nuevo

Ctrl+Mayús+D (⌘⇧D) compara primero los bytes, como hasta ahora (ADR 0062), y con los mismos dos archivos. Si son
idénticos, o la lectura falla, el diálogo de siempre lo dice. Si difieren, en tamaño o en contenido, y los dos se abren
como texto (§2), se abre la ventana de diferencias **en lugar del** diálogo; si alguno no es texto, el diálogo dice
desde qué byte difieren.

Primero los bytes porque es barato y porque así nunca se abre una ventana para decir «sin diferencias»: si los bytes
difieren pero todas las líneas son iguales, la ventana lo dice con esas palabras (difieren los saltos de línea o la
codificación), nunca un «sin diferencias» a secas.

Quien abre la ventana es `MainWindow`, por un delegado `OperationsViewModel.OpenDiff`: las operaciones no conocen los
visores, y la ventana no conoce la cola.

### 2. Abrir como texto: el visor más seguro que dé líneas

`FileViewing.OpenAsTextAsync` prueba los visores que reconocen el archivo, del más seguro al menos seguro, y se queda
con el primero que entrega un `TextView`. Así un Markdown, que el visor de Markdown reconoce mejor que el de texto, se
compara por sus líneas. Lo que un visor abra y no sea texto (una imagen, un PDF) se suelta en el acto. Un fallo de
lectura es la respuesta, como en F3, sin probar el siguiente.

### 3. Cada línea, un número; el texto no se guarda

Las dos columnas leen sus líneas como el visor de texto: por bloques, guardando algunos y soltando el resto (ADR 0035
§6). Comparar necesita todas las líneas, pero no su texto: cada línea se lee una vez, en el pool, en lotes de 4096, y se
convierte en un número (`LineIds`). La misma línea, en cualquiera de los dos archivos, recibe el mismo número.

- **Hash FNV-1a de 64 bits** sobre los caracteres UTF-16, no `string.GetHashCode`, que cambia en cada proceso. Dos
  líneas distintas con el mismo hash se mostrarían como iguales; con un millón de líneas distintas la probabilidad es
  del orden de una en diez millones. Se acepta: guardar el texto para confirmar costaría la memoria que esto ahorra.
- **Una línea de más de 65 536 caracteres no es igual a ninguna.** Se lee cortada, y dos líneas cortadas en el mismo
  punto pueden diferir después del corte.
- Se compara el texto decodificado: un archivo en UTF-8 y otro en UTF-16 con las mismas líneas no tienen diferencias,
  y cada columna muestra la codificación de su archivo.
- Los dos archivos se leen uno después del otro: un servidor SFTP o un archivo comprimido atiende una lectura a la vez.
- Lo que se muestra se vuelve a leer al desplazarse. Si una lectura falla después de comparar (se cayó la conexión), la
  franja de avisos lo dice; las filas no quedan vacías sin explicación.

### 4. El algoritmo: Myers O(ND) en espacio lineal, con tope

`LineDiff` calcula la secuencia de cambios más corta, línea por línea, con el algoritmo de Myers en espacio lineal (la
bisección de diff-match-patch), después de quitar el principio y el final comunes. Da tramos (`DiffHunk`) de líneas
distintas, sin un objeto por línea.

Tiene un tope de trabajo de 400 millones de pasos. Dos archivos grandes casi sin nada en común lo agotan: lo que falta se
da como un solo reemplazo, que es correcto pero no el más corto, y la ventana lo dice. Un tramo sin ninguna línea en
común no cuenta como aproximado: ahí reemplazarlo todo **es** lo más corto.

### 5. Filas calculadas, no guardadas

La vista lado a lado (`DiffRows`) se calcula desde los tramos al pedir cada fila: las líneas iguales se enfrentan, y en
un tramo distinto las líneas se emparejan en orden y el lado más corto se rellena con filas vacías. Guarda un número por
tramo y busca la fila por bisección, así un archivo de millones de líneas cuesta lo que cuestan sus cambios.

### 6. La ventana

- Dos columnas del mismo ancho, cada una con sus números de línea, con un desplazamiento vertical y horizontal compartido.
  El archivo de la izquierda queda a la izquierda aunque la interfaz vaya de derecha a izquierda, igual que el texto,
  como en el visor de texto.
- **Colores:** ámbar en una fila cambiada, y más fuerte entre lo que las dos líneas tienen en común al principio y al
  final; rojo en una línea que solo tiene el archivo de la izquierda, verde en una que solo tiene el de la derecha, y el
  otro lado vacío y gris. La aplicación tiene un solo tema, oscuro; los colores están en `Brand.axaml`.
- **Teclas:** F8 o Alt+↓ van a la diferencia siguiente; Mayús+F8 o Alt+↑, a la anterior. Esc o F10 cierran. Al
  terminar de comparar va a la primera diferencia. Cada diferencia se pone a un tercio de la altura y la siguiente se
  cuenta desde ahí, así la que ya se ve nunca se vuelve a pedir.
- **Copiar** (ADR 0068 §7): el ratón selecciona en un lado a la vez; Ctrl+C (⌘C) copia y Ctrl+A (⌘A) selecciona todo el lado
  del último clic.
- Sobre cada columna, el nombre de su archivo y su codificación; el lugar, al pasar el puntero. En el pie, cuántas
  diferencias, con plural CLDR.
- No es modal. Al cerrarla se sueltan los dos documentos. Si se descarga un plugin del que depende (el visor o el
  proveedor de cualquiera de los dos archivos), se cierra antes, como los demás visores (ADR 0035 §7).

## Medición

`Diff100k`, informativo, sin presupuesto: numerar las líneas de dos versiones de un archivo de 100 000 líneas con una de
cada cien cambiada, y calcular los cambios. 31,3 ms y 8,9 MB en un Mac con Apple Silicon. La lectura de los archivos no
entra.

De punta a punta, desde abrir los dos archivos hasta tenerlos comparados: dos de 300 000 líneas (unos 15 MB cada uno,
recién escritos, en la caché del sistema) con 3000 diferencias, 230 ms en el mismo Mac, medido una vez con una prueba
provisional que no quedó en la suite.

## Límites

- **Solo lectura.** No se copian bloques de un lado al otro ni se edita: eso sería un editor, fuera del núcleo.
- **Sin ignorar espacios, mayúsculas ni saltos de línea.** Dos líneas que solo difieren en un espacio final son distintas.
- **Más de 5 000 000 de líneas en un lado** y no se compara: se dice por qué. Un número por línea, más la búsqueda,
  tienen que caber.
- Abrir como texto un `.md` de hasta 4 MB lo lee y lo interpreta primero el visor de Markdown, que gana, y se suelta;
  uno mayor ese visor no lo reclama. Unos milisegundos de más, a cambio de no saltarse la elección normal de visores.
- No se actualiza si los archivos cambian con la ventana abierta, y no tiene búsqueda (F7) como el visor de texto.
- Los dos archivos los elige Ctrl+Mayús+D como siempre (ADR 0062). Tras Mayús+F2, con muchos marcados, hay que dejar
  marcados solo los dos que interesan o usar el cursor.

## Alternativas descartadas

- **Un atajo propio.** Dos teclas para «compara estos dos archivos» obligarían a saber de antemano si son texto.
- **Guardar todas las líneas para compararlas.** Con dos archivos de 100 MB serían cientos de MB de cadenas; el hash cuesta
  ocho bytes por línea distinta.
- **Una biblioteca de diff.** Las de .NET crean un objeto por línea y por cambio, y el algoritmo cabe en un archivo.
