# 0041 — Pestañas en cada panel, recordadas entre sesiones

**Estado:** aceptada · 2026-12-04 · M6

## Contexto

El usuario pidió pestañas en cada panel, como en otros gestores de doble panel: **Ctrl+T** (⌘T en macOS) abre una.
También pidió que se recuerden al cerrar y volver a abrir la app. Hasta ahora cada lado tenía un solo panel, y los dos
abrían en la carpeta de inicio (o la que llegaba por la línea de comandos).

## Decisión

### 1. Una pestaña es un panel entero

- **Cada pestaña es un `PanelViewModel` propio**, con su historial, sus marcas, su orden, su filtro y su cursor.
- **Cada lado (`PanelTabs`) guarda la lista y cuál se ve.** Siempre hay al menos una.
- **`Left` y `Right` siguen siendo paneles**: son la pestaña que se ve en cada lado.
  - Cambian al cambiar de pestaña y lo avisan.
  - Por eso las operaciones, los visores y las pruebas que ya existían no cambiaron.
  - Hay un solo `FilePanel` por lado, que cambia de `DataContext`; ya soltaba y tomaba los eventos del panel al
    cambiar.
- **La pestaña nueva copia el orden y la opción de archivos ocultos** de la que estaba activa y abre en su misma carpeta.
  - Su historial empieza ahí.
  - Tiene su ruta desde el primer momento: se guarda y se puede volver a ella antes de que llegue su listado.
  - Volver a una pestaña que todavía está listando no la lista otra vez.
- **Al volver a una pestaña, se lee su carpeta otra vez** (`ReloadAsync`, que conserva cursor y marcas).
  - No hay vigilancia de cambios, y una operación solo recarga los dos paneles que se ven. Por eso, sin releer, una
    pestaña de fondo en la misma carpeta quedaría desactualizada.
  - Enmendado por ADR 0054: la pestaña en pantalla sí sigue los cambios de su carpeta; una de fondo no vigila nada, y
    por eso se sigue releyendo al mostrarse.
  - Nada se guarda en disco: la invariante de no cachear listados sigue en pie.

### 2. Teclas y ratón

| Tecla | Acción |
|---|---|
| Ctrl+T / ⌘T | Pestaña nueva en el panel activo, a la derecha de la actual, en la misma carpeta |
| Ctrl+W / ⌘W | Cierra la pestaña activa; la última de un lado no se cierra y la ventana tampoco |
| Ctrl+Tab · Ctrl+Mayús+Tab | Pestaña siguiente · anterior del panel activo, dando la vuelta |

- **Ctrl+Tab también en macOS**: ⌘Tab es del sistema. El Finder y Safari usan Ctrl+Tab igual.
- **Ctrl+T y Ctrl+W no actúan dentro de un cuadro de texto**, como Ctrl+R.
- **Un clic en una pestaña la muestra y activa su lado.** Un clic con el botón del medio la cierra, como en los
  navegadores. También la cierra la × pequeña de cada pestaña (ADR 0055).
- **Arrastrar una pestaña la reordena, y un doble clic en la parte libre de la tira abre otra** (ADR 0067).
- **Las pestañas nunca toman el foco**: el teclado vuelve a las filas.
- **La tira de pestañas solo aparece con más de una** pestaña en ese lado.
  - Con una sola no se ve ni se mide, y no le cuesta nada al primer cuadro.
  - Cada pestaña muestra el nombre de su carpeta. En una raíz, que no tiene nombre, muestra la ruta, o el host en un
    servidor.
  - El tooltip muestra la ruta completa. No hay textos nuevos que traducir.
  - Si no caben en una fila, pasan a la siguiente (`WrapPanel`). Ninguna queda escondida.

### 3. Lo que se recuerda

`settings.json` guarda, para cada lado, las ubicaciones de sus pestañas en orden y cuál se ve:

```json
"tabs": {
  "left": { "current": 1, "locations": [
    { "scheme": "file", "path": "/Users/ana" },
    { "scheme": "zip", "path": "/docs", "archive": { "scheme": "file", "path": "/Users/ana/a.zip" } },
    { "scheme": "sftp", "path": "/srv", "user": "ana", "host": "example.org", "port": 22 }
  ] },
  "right": { "current": 0, "locations": [ { "scheme": "file", "path": "/Users/ana" } ] }
}
```

- **Cada ubicación va como datos, no como texto mostrado.**
  - Leer de vuelta la ruta mostrada (`/Users/ana/a.zip/docs`) exige saber qué nombres son archivos comprimidos.
  - Eso lo saben los módulos, y al arrancar todavía no hay ninguno cargado.
- **Cada ubicación se valida sola**, como algo escrito en la barra de direcciones. Una mala se descarta, y la pestaña
  actual sigue a su propia entrada (o pasa a ser la primera).
  - Esquema URI.
  - Ruta absoluta en el disco local, o empezando con `/` en cualquier otro sistema.
  - Usuario, host y puerto de servidor validados con `VfsAuthority.TryCreate`.
  - Como mucho 8 archivos comprimidos anidados y 64 pestañas por lado. Ctrl+T no abre la pestaña 65, así que nada se
    pierde al volver a leer el archivo.
- **No hay contraseñas**: nunca se guardan (ADR 0021).
- **Cuándo se guarda:**
  - al abrir, cerrar o cambiar de pestaña;
  - al cerrar la ventana;
  - antes de reiniciar para instalar una actualización (`UpdatesViewModel.BeforeRestart`).

  Navegar no escribe el archivo. Lo que cambió desde el último guardado se guarda al cerrar. Una corrida de medición
  (`TEKIUM_EXIT_AFTER_FIRST_RENDER`) no guarda nada, para no reemplazar las pestañas del usuario por la carpeta medida.

### 4. Al arrancar

`StartupTabs.Plan` decide en `Main`, antes de que exista la ventana:

- **Sin nada guardado**, una pestaña por lado en la carpeta de inicio, como antes.
- **Una carpeta en la línea de comandos** reemplaza la pestaña visible del lado izquierdo. Las demás se quedan.
- **Solo se lista la pestaña visible de cada lado.**
  - Las demás se restauran *diferidas* (`PanelViewModel.Defer`): tienen su ruta y su nombre, pero no leen nada ni se
    conectan a ningún servidor hasta que se muestran.
  - Al mostrarse, si su carpeta ya no existe, abren en la carpeta más cercana hacia arriba que exista.
  - Si el plugin que su ubicación necesita no está, abren donde las habría dejado descargarlo: la carpeta que contiene
    el archivo comprimido, o la de inicio.
- **El plan no le pregunta nada al disco.** Una carpeta guardada en un montaje de red caído trabaría `Main` antes de que
  exista la ventana. La carpeta se lista tal cual. Si no existe, el panel sube hasta la más cercana que sí exista
  (`PanelViewModel.OpenNearestAsync`), igual que una pestaña diferida.
- **El primer cuadro solo lista el disco local**, porque los plugins cargan después (ADR 0018):
  - **Pestaña visible dentro de un archivo comprimido local:** primero muestra la carpeta que lo contiene. Cuando
    cargan los plugins, entra al archivo.
  - **Pestaña visible en un servidor:** primero muestra la carpeta de inicio. Cuando cargan los plugins, se conecta.
  - En ambos casos solo sigue adelante si el usuario no se movió mientras tanto y si hay un módulo para esa ubicación.
    La ubicación pertenece al panel que abrió en pantalla, aunque el usuario ya haya cambiado de pestaña.

### 5. Plugins que se descargan y pestañas que se cierran

- **Descargar un plugin recorre todas las pestañas** de los dos lados, no solo las visibles (ADR 0020).
  - Una pestaña de fondo dentro de un `.zip` retenía la ruta y el contexto del plugin.
  - Una pestaña diferida no lista nada: solo cambia adónde abrirá.
- **Una pestaña cerrada se libera.**
  - Si una operación que salió de ella termina después y le pide recargar, no lista nada.
  - Deja de escuchar el cambio de idioma, que la habría mantenido viva para siempre.

## Verificación

- **Core:** el codec lee lo que escribe, descarta solo lo malo y aplica los topes (`TabsSettingsCodecTests`).
- **App, el plan de arranque:**
  - con nada guardado;
  - con una carpeta en la línea de comandos;
  - con una carpeta que ya no existe;
  - dentro de un archivo comprimido;
  - en un servidor;
  - y comprueba que solo consulta el disco por la pestaña visible (`StartupTabsTests`).
- **App, la ventana real (`TabsWindowTests`):**
  - Ctrl+T, Ctrl+Tab, Ctrl+Mayús+Tab y Ctrl+W, con la última pestaña y la ventana intactas.
  - Cada pestaña tiene su propio historial, y al volver a ella conserva cursor y marcas, y las flechas siguen desde ahí.
  - Volver a una pestaña nueva que todavía lista no la lista otra vez.
  - Una carpeta guardada que ya no existe abre en su padre.
  - Un clic en una pestaña del otro lado lo activa.
  - Las pestañas restauradas no listan nada hasta mostrarse, y una carpeta borrada abre en su padre.
  - Una pestaña cerrada no lista cuando se lo pide una operación.
  - Al descargar el plugin de archivos comprimidos, una pestaña de fondo dentro de un `.zip` sale del zip y el contexto
    del plugin se recolecta.
- **Arranque publicado** (`TEKIUM_EXIT_AFTER_FIRST_RENDER=1`, macOS arm64, 5 corridas, `HOME` temporal):
  - Una pestaña por lado: 265–276 ms en 4 corridas. La primera tras publicar tardó 1011 ms, como ya pasaba en M1.
  - 5 + 3 pestañas guardadas, una dentro de un `.zip` y otra en una carpeta borrada: 256–276 ms.
  - La pestaña visible guardada dentro del `.zip` vuelve a entrar al archivo cuando cargan los plugins.

## Consecuencias

- Las pestañas abiertas cuestan memoria: cada una conserva su listado mientras exista.
- Una pestaña de fondo no se actualiza sola: se relee al volver a ella.
- Con una sola pestaña no hay tira de pestañas. Por eso el ratón no puede abrir la segunda; para eso está Ctrl/⌘+T.
- Una pestaña visible en un servidor reconecta sola al arrancar, y puede pedir la contraseña si el agente no la tiene.
- Las teclas solo se probaron en Avalonia headless, que no pasa por el sistema. Falta confirmar en la app real que
  macOS no se queda con ⌘T, ⌘W o Ctrl+Tab.
- Lo que no se hizo: abrir la carpeta bajo el cursor en una pestaña nueva, bloquear pestañas o renombrarlas.
  Arrastrarlas llegó con el ADR 0067.
