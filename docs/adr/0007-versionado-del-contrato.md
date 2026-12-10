# 0007 — Versionado del contrato host↔plugin

**Estado:** aceptada · 2026-12-01

## Contexto
`Abstractions` es el contrato que comparten host y plugins (invariante 6). Las unions públicas hacen que **agregar un
caso sea un cambio incompatible**: un plugin compilado contra la versión anterior tiene un `switch` exhaustivo que no
conoce el caso nuevo.

## Decisión
- `ContractVersion.Major`/`Minor` en `Abstractions`. Hoy `0.18` (0.2: `ListNamesAsync`, ADR 0012; 0.3: `StatAsync`, `OpenReadAsync` y las interfaces opcionales de escritura y papelera, ADR 0013; 0.4: rutas dentro de archivos comprimidos, `Unreadable`, formatos por sufijo, búsqueda de proveedores y lectura con acceso aleatorio, ADR 0016; 0.5: sistemas remotos, ADR 0022; 0.6: `SecretQuestion.Retry`, ADR 0023; 0.7: transferencias en paralelo, ADR 0024; 0.8: visores, ADR 0035; 0.9: imágenes, ADR 0036; 0.10: documentos paginados, ADR 0037; 0.11: texto con formato, ADR 0038; 0.12: hojas de cálculo, ADR 0039; 0.13: presentaciones, ADR 0040; 0.14: empaquetadores, ADR 0042; 0.15: fuentes de conexiones, ADR 0052; 0.16: vigilancia de carpetas, ADR 0054; 0.17: sesiones remotas, ADR 0055; 0.18: texto de las páginas, ADR 0061).
- `Major` sube ante cualquier cambio incompatible, **incluido un caso nuevo en una union pública**. `Minor` sube ante
  adiciones compatibles (un miembro nuevo en un registro, un tipo nuevo).
- ~~En M4, el manifiesto de cada plugin declara la versión de contrato contra la que compiló.~~ Corregido por
  ADR 0015: la versión se lee de la referencia a `Abstractions` que quedó compilada en el plugin, no del manifiesto.
  El host **no carga** un plugin con otro `Major`, y lo informa como resultado esperado (union), no como excepción.
- Mientras `Major` sea 0 el contrato puede cambiar sin ceremonia, y por eso cualquier `Minor` puede romper: el host
  exige el `Minor` exacto (ADR 0015). Desde 1.0, un plugin con `Minor` menor o igual al del host carga.

## Consecuencias
Antes de agregar un caso a una union pública hay que decidir si vale romper a todos los plugins. Alternativa cuando no
vale: un caso genérico de extensión previsto desde el principio.
