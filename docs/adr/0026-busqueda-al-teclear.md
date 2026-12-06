# 0026 — Búsqueda al teclear en el panel

**Estado:** aceptada · 2026-12-02

## Contexto

Total Commander, Finder y el Explorador de Windows llevan el cursor a un archivo mientras se escribe su nombre sobre
la lista. El panel no lo hacía: lo más cercano era el filtro (la caja junto a la ruta), que oculta filas.

- **Saltar, no filtrar.** Lo que tienen en común los tres es que el cursor se posiciona; el filtro ya existe aparte.
- **No es la búsqueda de M7.** Recorre la vista ya cargada del panel, no el disco, así que no toca la regla de
  `IFileIndex` (PLAN §1, D12).
- **Va en el hilo de UI, una vez por tecla.** Una comparación con la cultura cuesta cerca de 1 µs. 100 000 filas sin
  coincidencia tardaron **80 ms** en un núcleo: cinco cuadros por tecla.

## Decisión

### Comportamiento (como Finder y el Explorador)

- **Escribir sobre las filas** (no en la caja de ruta, la de filtro ni un diálogo) lleva el cursor al **primer nombre
  que empieza** por lo escrito, contando desde arriba.
- **Las teclas se suman mientras llegan seguidas**; una pausa de **1 s** desde la última empieza una búsqueda nueva.
  Es lo que esperan Finder y el Explorador.
- **La misma letra repetida** (`b`, `b`, `b`) pasa al siguiente nombre que empieza por ella, después del cursor y dando
  la vuelta. Es el comportamiento del Explorador.
- **Sin coincidencia,** el cursor se queda donde está y el indicador lo marca.
- **La fila `..` nunca coincide.**
- **Comparación:** sin distinguir mayúsculas ni acentos, según la cultura del formato regional, la misma que ordena la
  vista (ADR 0009, invariante 7):
  - en español `ñ` es su propia letra, así que `n` no encuentra `ñu`;
  - en inglés es una `n` con marca, y sí la encuentra.
- **Ancho y tipo de kana sí cuentan**, como en el orden. La búsqueda se apoya en las claves de orden (ver
  "Rendimiento"), y .NET las distingue por ancho cuando no se pide `IgnoreWidth`, que el orden no pide.
- **Un prefijo sin peso** en la cultura (vacío, un guion suave, una marca combinante sola) no coincide con nada:
  coincidiría con todo.

### Teclas

- **Se escucha el texto, no las teclas** (`TextInput`): llega compuesto (teclas muertas, Option, métodos de entrada) y
  en la distribución del teclado. Los caracteres de control no son texto de búsqueda (Ctrl+letra llega como texto en
  algunas plataformas).
- **Space:**
  - con una búsqueda en curso, es parte del nombre (`my docs`);
  - sin ella, marca como siempre (ADR 0014);
  - una búsqueda no puede empezar con espacio en blanco. Así, si una plataforma entrega igual el texto de un Space ya
    usado para marcar, no arranca una búsqueda que impida marcar el siguiente.
- **`+`, `-` y `*`:** con una búsqueda en curso son parte del nombre; sin ella marcan, desmarcan e invierten (ADR 0050)
  y no empiezan una búsqueda.
- **Backspace:** con una búsqueda en curso borra el último carácter tal como se ve (un elemento de texto entero, no
  media pareja UTF-16); sin ella, sube de carpeta como siempre.
- **Esc** termina la búsqueda.
- **Cualquier otro movimiento del cursor** también la termina: flechas, clic, Enter, Tab, navegar, recargar.

### Indicador

- Al pie del panel: un ícono de lupa y el texto escrito, en color de aviso si no hay coincidencia. El texto es lo que
  escribió el usuario, así que no hay literal que traducir (invariante 8).
- Desaparece al terminar la pausa: un temporizador de la vista que llama a `ExpireTypeAhead`.

### Dónde vive

- **`Core`:**
  - `TypeAhead` lleva el texto, la pausa y la repetición. El tiempo entra como argumento: no hay reloj adentro;
  - `SortedView.FindByPrefix` busca en la vista.

  Los dos se escribieron test primero.
- **`PanelViewModel`** decide adónde va el cursor. Busca siempre en la vista que se muestra en ese momento, nunca en
  un índice guardado de una vista anterior.
- **`MainWindow`** reparte el texto y las teclas.
- **La búsqueda propia del `ListBox` de Avalonia** (`IsTextSearchEnabled`) queda apagada:
  - compara el texto de cada ítem, lo que crearía una fila por nombre en una lista virtualizada de 100 000;
  - no usa la cultura del formato;
  - no conoce la fila `..`.

## Rendimiento

Presupuesto nuevo: **una tecla en 100 000 filas, sin coincidencia, en 16 ms** (un cuadro a 60 Hz). Se deriva del
cuadro, no se ajusta a la medición. Medido en Release en esta Mac (12 núcleos: 8 de rendimiento y 4 de eficiencia):

| Versión | Sin coincidencia, inicial de 1/5 de las filas |
|---|---:|
| Un núcleo, comparación ICU por fila | 80,3 ms |
| Repartida entre núcleos | 18,1 ms |
| **Repartida, con filtro por byte inicial** | **7,2 ms** |
| La misma, con una inicial que ningún nombre tiene | 0,05 ms |

- **Filtro por byte inicial:**
  - al ordenar, la vista ya calcula la clave de orden ICU de cada nombre (D21), y ahora guarda su primer byte;
  - si un nombre empieza por el prefijo, su primer elemento de intercalación es el del prefijo, y también su primer
    peso primario y el primer byte de su clave. Así que un byte distinto descarta la fila sin llamar a ICU;
  - el filtro nunca descarta un acierto. Un test lo compara contra el recorrido completo en siete culturas con
    contracciones (danés `aa`, checo `ch`), letras que solo difieren por una marca (finés `v`/`w`), reglas de
    mayúsculas propias (turco `İ`/`ı`), kana y anchos;
  - cuesta un byte por nombre, de un arreglo del pool. El orden de 100 000 nombres sigue en 71 ms (presupuesto 140).
- **Reparto entre núcleos:**
  - por debajo de 8 192 filas se busca en el mismo hilo;
  - por encima, la vista se parte en tramos en el orden de búsqueda, y un tramo se detiene en cuanto uno anterior ya
    encontró.
- **Benchmarks:**
  - `TypeAheadMiss100k`, con presupuesto, busca `fz`. Su inicial es la más común del conjunto de prueba (factura,
    foto, final);
  - `TypeAheadMissLetter100k` solo se informa.
- **Caso que queda fuera del cuadro:** una carpeta de 100 000 nombres que empiezan todos por la misma letra (`IMG_…`)
  y una búsqueda que no coincide. El filtro no descarta nada, y vuelven los 18 ms repartidos, o más con menos núcleos.
  Se acepta: el caso es raro y no congela la ventana. Si molesta, el paso siguiente es buscar fuera del hilo de UI.

## Pendiente

**Probarlo con el teclado real.** Los tests headless inyectan el texto aparte de la tecla, y desde aquí no se puede
teclear en la ventana: la terminal no tiene permiso de accesibilidad. Hay que probar a mano:

- que Space con una búsqueda en curso agrega un solo espacio y no marca;
- que Backspace con una búsqueda en curso no sube de carpeta;
- `ñ`, una letra acentuada con tecla muerta, y una con Option.

## Alternativas descartadas

- **Filtrar mientras se escribe:** ya existe la caja de filtro, y ocultar filas cambia lo que las operaciones ven
  (ADR 0014).
- **Búsqueda binaria en la vista ordenada:** el orden natural rompe la contigüidad de los prefijos (`file1a`, `file2`,
  `file10`), y solo serviría al ordenar por nombre.
- **Filtro ordinal por primera letra:** no es exacto. En finés `v` encuentra `w`, y en checo `c` no encuentra `ch`.
- **Buscar fuera del hilo de UI:** la vista es del pool y se libera al cambiarla, así que habría que alargar su vida
  mientras dura la búsqueda. Con 7,2 ms no hace falta.
- **Ignorar ancho y kana:** obligaría a calcular otra clave por nombre solo para la búsqueda, el doble de llamadas a
  ICU al ordenar.

## Consecuencias

- La vista guarda su cultura y un byte por nombre. `FindByPrefix` busca con la misma cultura con la que se ordenó.
- Space y Backspace dependen de si hay una búsqueda en curso, y el indicador lo muestra.
- Un presupuesto más en `Budgets`, que no se sube para que pase.
