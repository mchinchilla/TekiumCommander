# 0010 — Contrato de localización: `msgctxt` como clave, miembros generados, catálogos validados por clave

**Estado:** aceptada · 2026-12-02 · precisa D10/D11 y cambia el diseño de `PLAN.md` §7 ("Cambio en caliente")

## Contexto
D10 fija un source generator sobre `.po` con los textos cargados de disco. D11 fija el cambio en caliente. Faltaba
decidir la clave, la forma de lo generado y qué pasa con un catálogo roto. §7 proponía un `ILocalizer` con un indexador
observable que notifica `Item[]`. Eso obliga a enlazar con claves en cadena (`[panel.column.name]`), que el generador no
puede verificar.

## Decisión
1. **Clave = `msgctxt`**, en minúsculas con segmentos separados por `.` o `_` (`panel.column.name`). El `msgid` es el
   texto en inglés. Cambiar el texto inglés no cambia la clave, así que las traducciones no se pierden.
2. **`lang/en.po` es la fuente de verdad** y lo lee `Tekium.Commander.Localization.Generator` (netstandard2.0, Roslyn
   incremental). Por cada clave genera un miembro en `App.Localization.Strings`:
   - un texto sin argumentos genera una **propiedad**, enlazable con bindings compilados;
   - un texto con `{0}`… genera un **método** con esos argumentos;
   - un plural (`msgid_plural`) genera un **método `(long count, ...)`**: `{0}` es la cantidad, que elige la forma, y
     `{1}`, `{2}`… son argumentos adicionales (por ejemplo "{1} de {0} archivos"). Así una frase con cantidad nunca se
     arma pegando fragmentos traducidos.

   Una clave que no está en `en.po` no compila. Clave duplicada, mal formada o un plural cuyo singular y plural leen
   argumentos distintos son errores de build (TCL001–TCL004).
3. **`Strings` es una instancia observable, no una clase estática.** Al cambiar de idioma reemplaza su tabla y emite
   `PropertyChanged("")`, y Avalonia vuelve a evaluar todos sus bindings; está verificado con un test headless. Los
   textos que salen de métodos (plurales, mensajes con argumentos) los recalculan los view models al recibir
   `LanguageChanged`. Las filas del panel se reconstruyen sobre la misma vista, sin volver a listar.
4. **Catálogos en tiempo de ejecución**: `lang/<cultura>.po` junto al ejecutable, leídos por `Core.Localization.PoParser`
   (TDD). La búsqueda sigue la cadena de culturas (`es-MX` → `es`) y termina en inglés, que está compilado. Las
   entradas `fuzzy` o vacías se ignoran, como hace gettext.
5. **Validación por clave al cargar**: cada traducción debe tener tantas formas plurales como indica su catálogo, y no
   puede leer argumentos que el inglés no da. Si no cumple, **solo esa clave** vuelve al inglés y se escribe una línea en
   el log. Un `.po` mal editado no tumba la app ni el idioma completo.
6. **Plurales**: el `Plural-Forms` del encabezado (la expresión C que escribe Poedit con datos CLDR) se compila una vez a
   un árbol pequeño, sin tablas de reglas en el código. Está probado con inglés, ruso, polaco (3 formas para enteros en
   gettext) y árabe (6). El número del conteo se agrupa según el formato regional ("12.345 archivos").
7. **Qué no pasa por el catálogo**: el nombre de producto en el título, las etiquetas de teclas (`F5`), `..` y las rutas
   (invariantes 8 y 11). Las lista el guarda de XAML en `Architecture.Tests`.
8. **El selector de idioma** lee `lang/` después del primer frame, no en el arranque. Cada idioma se muestra con su
   nombre nativo según el SO.

## Consecuencias
- Agregar un idioma = soltar `lang/xx.po` junto al ejecutable. Agregar una clave = editarla en `en.po`; el build obliga
  a usar el miembro generado.
- RTL: la ventana toma `FlowDirection` del idioma. Rutas, tamaños y fechas quedan LTR. Lo cubre un test headless con un
  catálogo árabe temporal que no se publica.
