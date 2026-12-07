# Interpretación de pedidos con IA

## Qué hace

Cuando la persona termina de hablar, la app manda al servidor **el texto** que ha reconocido el teléfono
(`POST /pedidos/interpretar`) y recibe:

| Campo | Ejemplo |
|---|---|
| `tipo` | `pedido`, `no_es_pedido` (botón pulsado sin querer, «me he equivocado», un saludo…) o `dudoso` |
| `productos` | `[{"producto": "Pan", "cantidad": "una barra"}, {"producto": "Leche", "cantidad": "dos litros"}]` |
| `textoCorregido` | El pedido escrito de forma clara para el voluntario |
| `respuesta` | La frase que la app lee en voz alta («He entendido: … Si está bien, toca Enviar pedido.») |
| `motor` | `reglas` o `claude` |
| `importeEstimado` | Precio aproximado en euros, redondeado hacia arriba (solo con Claude; con reglas, `null`). Servirá para la reserva en la tarjeta (Stripe). Si pasa de 200 €, `respuesta` avisa. |
| `excluidos` | Lo que GoMad no puede llevar y por qué: `[{"categoria": "tabaco", "motivo": "…"}]` (tabaco, lotería y apuestas, butano, medicamentos con receta, recados). Lo detectan siempre las reglas de `Reglas/ProductRules.cs`, también con Claude. |
| `contieneAlcohol` | `true` si pide bebidas alcohólicas (solo las ven y llevan voluntarios mayores de edad). |

Qué hace la app (MAUI y web) con la respuesta:

- **pedido**: pone el texto en el cuadro y lo lee en voz alta. La persona sigue teniendo que tocar «Enviar pedido»
  y confirmarlo: la IA **nunca envía nada sola**.
- **no_es_pedido**: no añade nada y le dice con calma que no se ha enviado nada.
- **dudoso**: añade el texto y le pide que lo revise.
- **Con `excluidos`**: el servidor ya lo ha quitado de `textoCorregido` y de `productos`, y `respuesta` avisa: «He
  entendido: pan y leche. He quitado el tabaco del pedido: …». Si se escribe a mano, `POST /pedidos` también lo quita
  y lo dice en `aviso`. Solo se rechaza (422) si no queda nada más que llevar.
- **Sin servidor o sin respuesta**: hace lo mismo que antes, añade lo oído y la persona lo revisa.

## Los dos motores

| | Reglas (`Ia/RuleBasedOrderInterpreter.cs`) | Claude (`Ia/ClaudeOrderInterpreter.cs`) |
|---|---|---|
| Coste | Gratis | Se paga por uso (ver abajo) |
| Detecta «me he equivocado», «nada», saludos | Sí, con una lista de frases | Sí, entendiendo el contexto |
| Se corrige a mitad («leche, no, mejor zumo») | Lo marca como `dudoso` | Se queda con lo último que dijo |
| Corrige errores del reconocedor («pan de mole») | No | Sí, solo si es evidente |
| Separa productos y cantidades | Por comas e «y» | Sí |

**Hoy se usan las reglas.** Si Claude falla, tarda más de 15 segundos o rechaza la petición, el servidor usa las
reglas automáticamente, así que la persona nunca se queda sin respuesta.

## Activar Claude (cuando haya financiación)

1. Crea una cuenta en la [Consola de Claude](https://platform.claude.com), añade un método de pago y crea una
   **clave de API**. Pon un **límite de gasto mensual** en la consola.
2. Dale la clave al servidor **sin escribirla en ningún fichero del repositorio**:
   - En el PC: `$env:IA__ClaveApi = "sk-ant-..."` (PowerShell) antes de `dotnet run`.
   - En la nube: un secreto (Secret Manager en Google Cloud) expuesto como la variable de entorno `IA__ClaveApi`.
     Ver [NUBE.md](NUBE.md).
3. Cambia en `appsettings.json` (o con la variable de entorno `IA__Proveedor`):
   ```json
   "IA": { "Proveedor": "Claude", "Modelo": "claude-opus-5-5", "SegundosMaximos": 15 }
   ```
4. Reinicia el servidor. En el registro aparece `Interpretación de pedidos: Claude (claude-opus-5-5)`.

Detalles técnicos: SDK oficial de Anthropic para C# (paquete NuGet `Anthropic`), salida en JSON con esquema fijo
(*structured outputs*), esfuerzo bajo (`effort: low`) porque la tarea es sencilla, y *fallback* en el servidor
(`server-side-fallback-2026-07-01`) por si el filtro de seguridad rechaza una petición.

### Qué modelo elegir

| Modelo | Precio (entrada / salida, por millón de *tokens*) | Coste aproximado por pedido |
|---|---|---|
| `claude-opus-5-5` (configurado) | 4 $ / 20 $ | ≈ 1–2 céntimos |
| `claude-haiku-5-5` | 0,10 $ / 0,50 $ | ≈ 0,05 céntimos |

Son estimaciones (≈ 1.000 *tokens* de entrada y unos cientos de salida por pedido): medidlo con los primeros pedidos
reales en la consola. Para listas de la compra, Haiku probablemente baste. Antes de cambiar, probadlo con una
batería de frases reales y comparad los resultados. Se cambia solo con `"Modelo": "claude-haiku-5-5"`.

## Privacidad

- A Claude solo se le envía **el texto del pedido**: ni nombre, ni teléfono, ni dirección.
- El texto puede contener datos de salud (productos de farmacia). Antes de activarlo hay que incluir a Anthropic como
  **encargado del tratamiento** en la política de privacidad y revisar sus condiciones de uso de datos de la API.
- **El audio nunca sale del teléfono hacia GoMad**: la transcripción la hace el propio teléfono (Android/iOS) o el
  navegador. La API de Claude no recibe audio, solo texto.

## Ideas para más adelante

- Guardar `productos` en el pedido para que el voluntario vea una lista con casillas.
- Batería de pruebas con frases reales (anonimizadas) para comparar reglas, Opus y Haiku antes de cambiar nada.
