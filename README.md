# Feature scripts de Onshape

- `nut_pocket.fs`: pocket hexagonal / trampa lateral para tuercas (referencia).
- `g3_fillet.fs`: fillet G2 / G3 ("estilo Apple") en aristas rectas. **v1 experimental.**

## Cómo cargarlo en Onshape

1. En un documento: botón **+** (abajo a la izquierda) → **Create Feature Studio**.
2. Borrá todo el contenido y pegá `g3_fillet.fs`. Hacé **Commit**.
3. En el Part Studio: **Custom features** (ícono de la toolbar) → agregá *G3 Fillet* desde este documento.

## Parámetros

| Parámetro | Qué hace |
|---|---|
| Edges | Aristas **rectas** entre dos caras **planas**. Pueden ser convexas (recorta) o cóncavas (agrega material). |
| Setback | Distancia desde la arista hasta donde arranca la curva, medida sobre cada cara. |
| Continuity | G2 (Bézier de grado 5) o G3 (grado 7). Sirve para comparar las dos. |
| Shape | Cuánto "llena" la esquina. 1 = más cerca de un canto vivo y más curvado en el centro; 0.2 = casi un chaflán redondeado. |

**Equivalencia aproximada con un fillet circular (esquina de 90°):** a igual "masa visual" en el centro,
`setback ≈ 1.35 × R` con shape 0.7, `≈ 2.1 × R` con 0.9. O sea, si hoy usás un fillet de R 3 mm,
probá setback 4 mm.

## Cómo probarlo

1. Hacé un cubo de 40 mm.
2. G3 Fillet en las 4 aristas verticales, setback 8 mm.
3. Al lado, otro cubo con un fillet nativo circular de R 6 mm en las mismas aristas.
4. Comparalos con **Curvature analysis** / **Zebra stripes** (menú de vista): en el circular las
   rayas se quiebran en el borde del fillet; en el G3 tienen que entrar suaves.

## Cómo funciona

El perfil es una sola curva de Bézier. Si los primeros `k+1` puntos de control están alineados sobre
una cara, la curva sale de esa cara con curvatura 0 (k=2, G2) y, además, con derivada de curvatura 0
(k=3, G3). El perfil se extruye a lo largo de la arista y se resta del sólido (o se suma, si la
arista es cóncava).

## Limitaciones de la v1

- Solo aristas rectas entre caras planas.
- Donde se juntan 3 aristas en un vértice no hay vertex blend: la esquina queda "a inglete".
  Flujo recomendado: G3 en las aristas verticales (planta tipo iPhone) y después el **Fillet nativo
  con cross section "Curvature"** (G2) sobre el contorno superior, que ya es curvo.
- Si el setback es mayor que el ancho de la cara, el resultado sale raro (no se valida).
