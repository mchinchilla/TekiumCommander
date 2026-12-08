# 0056 — Favoritos: menú Ctrl/⌘+D y barra opcional

**Estado:** aceptada · 2026-12-08 · M6

## Contexto

El usuario pidió una barra de rutas o conexiones favoritas. Debía poder actualizarse, reordenarse y quitarse, y ser
sutil: que no ocupe espacio o que se pueda apagar desde Configuración.

- Total Commander resuelve lo mismo con su *Directory Hotlist* en Ctrl+D: un menú, sin espacio fijo en pantalla.
- Una barra visible es más rápida con el ratón, pero cuesta una línea sobre los paneles.
- Se hacen las dos cosas: el menú siempre y la barra cuando el usuario la pide.

## Decisión

### 1. Qué es un favorito

- **Un favorito es un nombre y un lugar:** `SavedFavorite(Name, Location)`, con cualquier `VfsPath` que una pestaña
  pueda tener. Puede estar en el disco, en un servidor (`sftp://…`) o dentro de un archivo comprimido.
- No es una conexión guardada (ADR 0052). Una conexión describe un servidor; un favorito es un sitio cualquiera, también
  en un servidor. No se fusionan.
- **Se guardan en `settings.json`** como las conexiones: el arreglo `favorites`, con el mismo `LocationDocument` de las
  pestañas (ADR 0041), más `favoritesBar` (booleano, apagado por omisión).
  - Cada entrada se valida por separado. Una mala se descarta y las demás quedan.
  - El máximo es 256 entradas; los nombres se recortan y se cortan en 128 caracteres.
  - Nunca se guarda una contraseña.
- **Los cambios son funciones puras en `Core`** (`FavoriteList`): agregar, mover, renombrar, apuntar a otro lugar y
  quitar.
  - Cada una devuelve una lista nueva. Si no cambia nada (lugar repetido, índice fuera de rango, lista llena), devuelve
    la misma.
  - El nombre inicial es el de la carpeta, como el título de una pestaña. La raíz de un servidor toma el nombre del
    host y la raíz de un archivo comprimido, el del archivo.

### 2. El menú: Ctrl+D, ⌘D en macOS

- Funciona siempre, con la barra visible o no. Fuera de un cuadro de texto, como las otras teclas.
- Se abre centrado sobre el panel activo, sin un lado fijo, para que RTL no lo desplace (invariante 10).
- Contiene:
  - «Agregar la carpeta actual», desactivado si ya está guardada;
  - los favoritos en orden, con el ícono de carpeta o de servidor, y la dirección como ayuda;
  - mostrar u ocultar la barra.

### 3. La barra

- **Una línea delgada entre la franja superior y los paneles**, solo si se activa en Configuración o con el clic
  derecho de la franja superior (junto a mostrar u ocultar la barra de herramientas, ADR 0033).
- **Fichas discretas:** texto pequeño atenuado, sin fondo hasta que el puntero pasa encima. Nunca toman el foco del
  teclado.
- **Nunca una segunda línea.** Un panel propio (`FavoritesPanel`) coloca las fichas que caben enteras; las demás no se
  dibujan.
  - Si sobra alguna aparece el botón », que abre el mismo menú con todas.
  - Un nombre largo se corta con «…» a los 180 px.
- **Vacía** dice cómo agregar uno: «Sin favoritos aún: ⌘D guarda la carpeta actual». La tecla va sin traducir
  (invariante 11).
- **Clic** abre el favorito en el panel activo. **Clic central** lo abre en una pestaña nueva al lado, como en los
  navegadores, y el panel activo se queda donde estaba.
- **Clic derecho** sobre una ficha ofrece:
  - renombrar (un diálogo que no acepta vacío);
  - apuntar a la carpeta actual (se conserva el nombre);
  - mover antes o después, para quien no arrastra;
  - quitar de favoritos (no toca la carpeta).
  - Sobre el espacio libre de la barra se abre el menú del punto 2.
- **Arrastrar una ficha** la reordena: se suelta antes de la primera ficha cuyo centro queda después del puntero.
  - Las coordenadas son lógicas, así que en RTL funciona igual.
  - Soltar no abre el favorito.

### 4. Abrir un lugar que ya no existe

- Abre la carpeta existente más cercana hacia arriba, igual que una pestaña restaurada (`OpenNearestAsync`, ADR 0041).
- El favorito no se borra solo: puede ser un disco desmontado o un servidor apagado por un rato.
- Un favorito en un servidor conecta como cualquier ruta escrita: pide la contraseña si hace falta y aparece en la lista
  de servidores en uso (ADR 0055).

### 5. El arranque

- La barra está apagada por omisión y no se mide ni se dibuja. Encendida, son fichas de texto sin listar nada.
- **El arranque no cambia:** mediana de 573,5 ms antes y 551,0 ms después, hasta el primer cuadro y medido desde
  fuera del proceso. Se hicieron 32 corridas intercaladas de cada versión, con publicación Release,
  `TEKIUM_EXIT_AFTER_FIRST_RENDER` y una carpeta de 30 archivos recién creada, con la barra apagada (por omisión). La
  diferencia es ruido.

## Lo que no hace

- **Arrastrar una carpeta desde un panel a la barra no la agrega.** Los paneles aún no arrastran nada (no hay
  arrastrar y soltar en la app). Se agrega con Ctrl/⌘+D.
- **No hay atajos numerados** (Ctrl+1…9) ni carpetas de favoritos anidadas. Se agregarían si el uso lo pide.
- **No hay deshacer para quitar un favorito.** Se vuelve a agregar con Ctrl/⌘+D desde esa carpeta.

## Consecuencias

- **Configuración:** `favorites` y `favoritesBar` en `settings.json`. Un archivo viejo, sin esos campos, arranca sin
  favoritos y sin barra.
- **Catálogo:** 14 claves nuevas (`favorites.*`, `settings.favorites*` y `dialog.favorite.*`), en `en` y `es`.
- **Pruebas:**
  - Core: el formato en `settings.json` (6 pruebas) y las operaciones de la lista (9 pruebas, 14 casos).
  - App, todas con la ventana real:
    - la barra apagada por omisión y encendida desde Configuración;
    - clic y clic central reales sobre las fichas;
    - el menú de Ctrl/⌘+D sin barra, que agrega la carpeta actual y abre un favorito, con captura;
    - arrastrar una ficha con el ratón;
    - el menú de una ficha que la mueve y la quita;
    - 40 favoritos en una sola línea con », con captura.
