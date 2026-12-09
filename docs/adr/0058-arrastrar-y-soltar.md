# 0058 — Arrastrar y soltar: entre paneles, con Finder/Explorer y a la barra de favoritos

**Estado:** aceptada · 2026-12-09 · M6

## Contexto

El usuario reportó que la app no tenía arrastrar y soltar:

- entre los dos paneles;
- entre la app y Finder, en los dos sentidos;
- de una carpeta a la barra de favoritos. El ADR 0056 lo dejó fuera porque los paneles aún no arrastraban nada.

## Decisión

### 1. Qué se arrastra

- **Lo marcado, si la fila apretada está marcada; si no, solo esa fila.** Es la regla de Total Commander. La fila `..`
  no se arrastra.
- El arrastre empieza cuando el puntero se mueve 6 px con el botón izquierdo apretado. Un clic y un doble clic siguen
  igual.
- **Los datos son dos formatos:**
  - Uno **solo del proceso** (`DraggedEntries`, con `DataFormat.CreateInProcessFormat`). Lleva cualquier `VfsPath`
    (disco, servidor o dentro de un archivo comprimido), dice cuáles son carpetas y de qué panel salieron. Es lo que
    leen el otro panel y la barra.
  - **Archivos del sistema**, uno por ítem, solo para las rutas locales. Es lo que lee Finder o Explorer.
- Lo de un servidor o un archivo comprimido no sale de la app: Finder no recibe nada de eso. Para sacarlo se copia antes
  a una carpeta local (F5).

### 2. Soltar en un panel

- **El destino es la carpeta bajo el puntero, si es una fila de carpeta; si no, la carpeta del panel.**
- **Copia por omisión; mueve con Mayús**, como Total Commander. En macOS también con ⌘, como Finder.
  - Si el origen no permite lo pedido (Finder desde un volumen de solo lectura), se hace lo que permite.
- **Se pregunta lo mismo que con F5/F6:** el diálogo con el destino ya escrito. Un error del ratón cuesta un Esc. Por
  debajo pasa por la misma cola, con el mismo informe y el mismo deshacer (`OperationsViewModel.DropAsync`).
- **No se acepta** (el cursor muestra que no se puede, sin preguntar nada) cuando:
  - el destino está dentro de un archivo comprimido (solo lectura, ADR 0017);
  - se suelta en la misma carpeta de donde salió;
  - se suelta una carpeta dentro de sí misma o de algo suyo.
- Mover desde un archivo comprimido se rechaza como con F6.
- El panel donde se suelta pasa a ser el activo. Al terminar, los dos paneles listan de nuevo y el de origen pierde sus
  marcas.
- Si Finder mueve lo que salió de un panel, ese panel lista de nuevo.

### 3. Soltar en la barra de favoritos

- **Solo carpetas:** las que traiga el arrastre se guardan donde caen, entre las fichas, con la misma regla de posición
  que al reordenar (ADR 0056 §3). Un archivo no es un lugar y se ignora.
- Vale desde un panel (también una carpeta de un servidor) y desde Finder.
- Una carpeta ya guardada no se repite. Las operaciones están en `Core` (`FavoriteList.Insert`).

### 4. La barra recibe clics y arrastres en su espacio libre

- La barra no tenía fondo. Por eso, con una ficha ya agregada, el clic derecho en el espacio libre no abría el menú
  del ADR 0056 §3: solo el aviso de barra vacía recibía el clic.
- Ahora tiene un fondo transparente, que también permite soltar ahí.

## Lo que no hace

- **No hay indicador de destino** mientras se arrastra, más allá del cursor del sistema. Se agregaría si hace falta.
- **No se arrastra desde Finder hacia una pestaña** ni a la franja superior.
- **No se arrastra texto ni imágenes sueltas**, solo archivos.

## Consecuencias

- **Sin claves nuevas en el catálogo:** el diálogo es el de F5/F6.
- **Pruebas:**
  - Core: insertar en la lista de favoritos (2 pruebas, 6 casos).
  - App, con la ventana real (headless):
    - soltar en el otro panel copia después de la pregunta;
    - Mayús mueve, y una fila de carpeta es el destino;
    - soltar donde ya estaban no pregunta nada;
    - una carpeta soltada en la barra se guarda y un archivo no;
    - el clic derecho en el espacio libre de la barra abre el menú.
- **Sin probar automáticamente:** el lado que inicia el arrastre (el sistema operativo lo conduce y headless no lo
  tiene) y Finder en los dos sentidos. Se verifican a mano en la app real.
