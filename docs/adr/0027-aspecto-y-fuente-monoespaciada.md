# 0027 — Aspecto moderno sin costo y OpenMono para rutas y tamaños

**Estado:** aceptada · 2026-12-03

## Contexto

La ventana se veía cuadrada y vieja:

- rectángulos de 1 px;
- un cursor que era una franja azul sólida con un marco blanco;
- teclas de función como botones grises.

El usuario pidió modernizarla sin afectar el rendimiento. Lo que sí cuesta (transparencia, acrílico) quedaría como
opción en una pantalla de configuración. También propuso OpenMono como fuente.

Decisiones del usuario:

- **Primero un rediseño por defecto sin costo de rendimiento.** La configuración (transparencia, acrílico) va en un
  paso siguiente, con su propio ADR.
- **OpenMono solo en lo monoespaciado:** rutas, tamaños y el texto de la búsqueda al teclear. Nombres y menús siguen
  en Inter, que es más compacta para nombres largos.

## Decisión

### Aspecto

Capas planas, esquinas redondeadas y líneas finas. Sin sombras, desenfoque ni transiciones. En las filas solo cambia
un fondo.

- **Paneles:** una capa elevada (`TcPanel`) con radio de 10 y una línea fina; el activo lleva un borde de acento
  suave. El contenido va con margen interior, no recortado a la forma redondeada.
- **Cursor:** una píldora de radio 6, separada 2 px del borde del panel:
  - cian traslúcido en el panel activo;
  - gris en el inactivo.

  El marco de foco blanco se quita. Qué panel tiene el teclado lo dicen el tinte y el borde del panel.
- **Filas marcadas:** el mismo matiz de destino, más claro (`TcTargetLight`, `#B69CFF`), para que se lea también sobre
  el tinte del cursor. *Reemplazado por ADR 0050: ahora son rojas (`TcMark`, `#FF8585`).*
- **Encabezados de columna:** etiquetas discretas, en color apagado y 12 px; la flecha de orden lleva el acento.
- **Teclas de función:** chips planos.
- **Barra de herramientas y franja de progreso:** la misma capa que los paneles, redondeadas.
- **Controles de Fluent:** radio de 6 (`ControlCornerRadius`) y de 8 en superposiciones (`OverlayCornerRadius`).
- **La fila sigue midiendo 22 px.** `AppearanceTests` lo comprueba, porque una fila más alta cambiaría cuántas se
  materializan.
- **Márgenes simétricos en horizontal** (invariante 10). Las capturas en árabe se revisaron.

### OpenMono

- **Qué es:** OpenMono 1.001, de Anomaly, una versión de Iosevka, con licencia SIL OFL 1.1 y sin nombre reservado.
  Procedencia y hash en `src/Tekium.Commander.App/Assets/Fonts/OpenMono/ORIGEN.md`.
- **Qué se incluye:** Regular y SemiBold, sin modificar, como recursos de `App`. Son 1,19 MB cada uno: **2,4 MB**, no
  los ~1,2 MB que se estimaron con la página del proyecto.
  - SemiBold y no Bold, porque las filas marcadas usan SemiBold. Sin ese archivo, Avalonia lo engrosaría de forma
    sintética. Un test comprueba que se usa el archivo real.
- **La licencia viaja con la fuente:** `licenses/OpenMono-OFL.txt` junto al ejecutable, en la salida de `publish` y en
  el `.app`.
- **Sin cobertura de árabe, hebreo ni CJK.** Esos textos caen a las fuentes del sistema.
- **Con fuente propia, se ve igual en todos los sistemas.** Antes se pedía JetBrains Mono, que no se incluía, y caía a
  SF Mono, Menlo o Consolas según el sistema.

### El texto se dibuja como está escrito

Ninguna ligadura ni sustitución contextual puede cambiar cómo se lee un nombre o una ruta.

- **El problema, que ya existía:** Inter dibujaba el archivo `a->b 3x4.txt` como `a→b 3×4`. OpenMono, con sus rasgos
  por defecto, une `->` y `!=`.
- **La regla:** cada ventana (la principal y los diálogos) lleva `FontFeatures="-calt, -liga, -dlig"`, y todo su texto
  la hereda, incluidas las cajas de texto.
- **Cómo se comprueba:** un test compara los glifos de `->`, `!=`, `==`, `<=`, `www`, `fi` y `3x4` con los del mapa
  de caracteres de la fuente, en los nombres (Inter), los tamaños y la caja de ruta (OpenMono). Otro test muestra que
  sin la regla OpenMono sí los uniría.
- **El árabe sigue uniendo sus letras:** eso lo hacen rasgos obligatorios que la regla no toca.

## Rendimiento

Medido en Release en esta Mac. El directorio de 100 000 archivos tenía vnodes vivos, porque lo recorrieron los
benchmarks del día: es el mejor caso. Siete corridas alternando las versiones, en medianas:

| Versión | Primer cuadro |
|---|---:|
| Antes | 316 ms |
| Estilos nuevos, fuente vieja | 329 ms |
| Estilos nuevos y OpenMono | 329 ms |
| Estilos nuevos sin la regla de ligaduras | 313 ms |

- **La fuente no cuesta nada medible.**
- **Los estilos tampoco.**
- **La regla de ligaduras cuesta ~13 ms una sola vez,** al preparar la forma del texto con rasgos no predeterminados.
- **Por fila no cuesta nada:** dar forma a 5 000 nombres tarda lo mismo con la regla que sin ella (51–54 ms contra
  54–56 ms).
- **Navegar al directorio no cambia:** 92–104 ms contra 92–99 ms; `present` en 2,5–3,2 ms.
- **Arranque:** el presupuesto es de 400 ms (PLAN §4), y queda en ~329.
- **Paquete:** +2,4 MB, casi nada en un paquete de 80 MB.

## Alternativas descartadas

- **OpenMono en toda la interfaz:** la descartó el usuario. Los nombres largos se cortarían antes.
- **Recortar la fuente** (solo latín, griego y cirílico): la licencia lo permite, pero ahorra ~1 MB a cambio de un
  paso de construcción y de una fuente modificada que habría que renombrar o justificar.
- **Apagar las ligaduras solo en OpenMono:** Inter también cambia nombres (`3x4` → `3×4`), y la regla en la ventana
  cubre las dos fuentes y los diálogos con un solo lugar.
- **Mantener el marco de foco:** sobre una píldora redondeada se veía como un rectángulo pegado.

## Consecuencias

- **Tokens nuevos en `Brand.axaml`** (PLAN §9): `TcPanel`, `TcField`, `TcHairline`, `TcTargetLight` y los tintes del
  cursor.
- **`AppearanceTests` guarda capturas** de los estados que importan: cursor sobre fila normal y sobre fila marcada,
  panel inactivo, búsqueda al teclear con y sin coincidencia, y un diálogo. Se generan con `TEKIUM_SNAPSHOT_DIR`.
- **Pendiente,** que este cambio no resuelve:
  - Inter viene en el paquete `Avalonia.Fonts.Inter`, también con OFL, y su licencia todavía no viaja con la app;
  - la configuración del aspecto (transparencia, acrílico, densidad) es el paso siguiente.
