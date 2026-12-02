# 0007 — Versionado del contrato host↔plugin

**Estado:** aceptada · 2026-12-01

## Contexto
`Abstractions` es el contrato que comparten host y plugins (invariante 6). Las unions públicas hacen que **agregar un
caso sea un cambio incompatible**: un plugin compilado contra la versión anterior tiene un `switch` exhaustivo que no
conoce el caso nuevo.

## Decisión
- `ContractVersion.Major`/`Minor` en `Abstractions`. Hoy `0.3` (0.2: `ListNamesAsync`, ADR 0012; 0.3: `StatAsync`, `OpenReadAsync` y las interfaces opcionales de escritura y papelera, ADR 0013).
- `Major` sube ante cualquier cambio incompatible, **incluido un caso nuevo en una union pública**. `Minor` sube ante
  adiciones compatibles (un miembro nuevo en un registro, un tipo nuevo).
- En M4, el manifiesto de cada plugin declara la versión de contrato contra la que compiló. El host **no carga** un
  plugin con otro `Major`, y lo informa como resultado esperado (union), no como excepción.
- Mientras `Major` sea 0 (antes de M4) el contrato puede cambiar sin ceremonia.

## Consecuencias
Antes de agregar un caso a una union pública hay que decidir si vale romper a todos los plugins. Alternativa cuando no
vale: un caso genérico de extensión previsto desde el principio.
