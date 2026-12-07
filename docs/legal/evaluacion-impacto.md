# Evaluación de impacto en protección de datos (EIPD): borrador

> Documento interno (RGPD art. 35). Es **obligatoria antes de empezar a tratar datos reales**, porque GoMad
> junta dos criterios de la lista de la AEPD: datos de categorías especiales (salud) e interesados vulnerables
> (personas mayores o dependientes). Este borrador adelanta el trabajo. Terminadlo con la herramienta gratuita
> **Gestiona EIPD** de la AEPD (www.aepd.es) y con quien os asesore.

## 1. Descripción del tratamiento

Personas mayores dictan o escriben un pedido en la app. El teléfono convierte la voz en texto y el servidor lo
interpreta (con reglas o, opcionalmente, con la API de Claude) y lo guarda junto con su nombre, teléfono y
dirección. Los voluntarios del municipio ven solo la lista y el código postal; el que acepta el pedido ve sus datos, compra y
entrega. El historial se guarda mientras la persona use GoMad y se borra con «Borrar mis datos». Flujo y sistemas: ver el `README.md` del repositorio y `docs/NUBE.md`.

## 2. Necesidad y proporcionalidad

| Pregunta | Respuesta |
|---|---|
| ¿Hace falta cada dato? | Nombre, teléfono y dirección: imprescindibles para entregar y avisar. Contenido del pedido: es el servicio. No se piden DNI, fecha de nacimiento, ubicación ni datos bancarios. |
| ¿Se puede evitar el dato de salud? | No del todo: la persona decide qué pide. Se minimiza: no se pregunta por enfermedades, no se llevan medicamentos con receta y solo el voluntario que acepta ve quién pide. |
| ¿Quién accede? | Solo los voluntarios del municipio del código postal. |
| ¿Cuánto tiempo? | Mientras la persona use GoMad (decisión del piloto, pregunta S7); se borra todo con «Borrar mis datos». Configurable (`Privacidad:DiasPedidosEntregados` y `DiasPedidosSinEntregar`). |
| ¿Cómo se informa? | Política de privacidad en lenguaje sencillo, con resumen; casilla de consentimiento explícito; se puede leer desde la app. |
| ¿Cómo ejerce derechos? | «Borrar mis datos» en la app y en la web; correo; un familiar puede ayudar. |

## 3. Riesgos y medidas

| Riesgo | Probabilidad / impacto sin medidas | Medidas | Riesgo que queda |
|---|---|---|---|
| Un voluntario usa los datos para otra cosa (visitas no deseadas, estafas) | Media / Alto | Compromiso de confidencialidad firmado; acceso solo a su municipio; acreditación; baja inmediata que anula sus sesiones | Bajo-medio |
| Robo o pérdida del móvil de un voluntario con la sesión abierta | Media / Medio | Sesión de 12 h; sesión guardada cifrada (SecureStorage); dar de baja anula la sesión al momento; procedimiento de brechas | Bajo |
| Alguien adivina contraseñas de voluntarios | Baja / Alto | Hash PBKDF2; límite de 5 intentos por minuto; mismo tiempo de respuesta exista o no el usuario | Bajo |
| Acceso a la base de datos por un atacante | Baja / Alto | Firestore sin acceso para clientes; credenciales fuera del código; claves con hash; pocos datos y por poco tiempo | Bajo |
| La persona no entiende qué acepta (personas mayores) | Media / Medio | Texto corto y claro; resumen al principio de la política; un familiar puede ayudar; se puede borrar todo en cualquier momento | Bajo-medio |
| La IA interpreta mal y se envía otro pedido | Media / Bajo | La persona siempre revisa y confirma; el voluntario llama antes; no hay decisiones automáticas | Bajo |
| Datos enviados a proveedores fuera de la UE | Media / Medio | Región UE; contratos de encargado (DPA); a la IA solo le llega el texto del pedido | Bajo |
| Pedido de broma o con datos de otra persona | Media / Bajo | El voluntario llama antes de ir; límite de peticiones | Bajo |

## 4. Conclusión (a completar)

[Tras revisar las medidas, ¿el riesgo que queda es aceptable? Si fuera alto, hay que consultar a la AEPD antes de
empezar (art. 36).]

Fecha: [FECHA] · Revisado por: [NOMBRE] · Próxima revisión: [FECHA + 1 año, o antes si cambia el tratamiento].
