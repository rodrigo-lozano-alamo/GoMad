# Reglas de negocio de GoMad: estado

Este documento parte de las respuestas a [PREGUNTAS ABIERTAS SOBRE GOMAD](../PREGUNTAS%20ABIERTAS%20SOBRE%20GOMAD.pdf).
Cada regla lleva el número de su pregunta, para poder buscarla, y aparece en uno de estos tres grupos:

1. **🔒 Necesita permiso o confirmación** de la UFV o del Ayuntamiento de Galapagar. Algunas ya funcionan con un
   valor provisional y otras están esperando la decisión.
2. **⏳ No implementado todavía.** Casi todo depende de la financiación; algo se ha dejado para más adelante a
   propósito.
3. **✅ Hecho**: funciona ya en el servidor, en la app y en sus pruebas.

> Estado a 7 de diciembre de 2026. El servidor pasa 36 pruebas automáticas (`dotnet test GoMad.Server.Tests`).
> La app compila para Android y Windows, **pero todavía hay que probarla en un móvil** (ver el final).
> La **versión web** (`GoMad.Server/wwwroot`) tiene las mismas funciones que la app y se ha probado de principio a fin
> en el navegador: es la forma más rápida de probarlo todo en el ordenador.

---

## 1. 🔒 Necesita permiso o confirmación

### Del Ayuntamiento de Galapagar

| # | Qué hay que confirmar | Qué hay ahora | Dónde se cambia |
|---|---|---|---|
| 4.5 | **Horario de reparto**: hemos propuesto de lunes a sábado, de 9:00 a 20:00. | Funciona con ese horario. Fuera de él, la app dice «Ahora no hay reparto. Un voluntario lo recogerá a partir de mañana a las 9:00». | `appsettings.json` → `Municipios:80634:Horario`. No hay que tocar código. |
| 6.4 | **Protocolo cuando la persona no abre o hay una emergencia.** | Hay un protocolo **provisional** y guiado en el botón «Problema en la entrega» de la app del voluntario: 1) ante una emergencia, 112; 2) llamar a la persona; 3) llamar a sus contactos de emergencia; 4) avisar al coordinador. Cada paso queda anotado en el pedido, y la app recuerda siempre que no se deja la compra en la puerta. | `MiPrimerProyecto/VolunteerPage.xaml.cs` (sección «Protocolo de entrega»). |
| 6.4, 6.6 | **Teléfono del coordinador de voluntarios.** | Hay un hueco para él, pero está vacío. Mientras no lo haya, la app solo dice «Avisa al coordinador». | `appsettings.json` → `Municipios:80634:TelefonoCoordinador`. |
| 6.1 | **Qué voluntarios pueden entrar.** Hemos propuesto entrevista y compromiso de confidencialidad, y que el ayuntamiento decida si pide certificados (por ejemplo, el de delitos sexuales). | Solo pueden entrar las cuentas que demos de alta nosotros. Hay modelo de acuerdo en `docs/legal/acuerdo-voluntariado.md`. | Organizativo. |
| 6.2 | **Voluntarios menores de edad**: autorización, ir siempre con un adulto y no llevar alcohol. | Si una cuenta está marcada como menor, **no ve** los pedidos con alcohol ni puede aceptarlos. La autorización y el ir acompañado no los controla la app. | `appsettings.json` → `Voluntarios:*:MayorDeEdad`. |
| 6.9 | **Cómo cuentan las horas para el certificado de voluntariado.** | La app cuenta los pedidos entregados y calcula unas horas aproximadas: de «Lo llevo yo» a «Entregado», con un máximo de 3 h por pedido y redondeado a medias horas. | `GoMad.Server/Program.cs` → `/voluntarios/resumen`. |
| 5.6 | **Reembolso de gastos del voluntario** (gasolina) a través del programa de voluntariado. | Nada en la app. Solo podemos dar los datos de pedidos y horas de cada voluntario. | Organizativo. |
| 7.4 | **Coordinador o Servicios Sociales como contacto de emergencia**, con el consentimiento de la persona. | Funciona: cualquiera puede pedir ser contacto con el código GoMad de la persona, y ella tiene que aceptarlo. Falta que el ayuntamiento diga si quiere hacerlo y con qué teléfono. | Organizativo. |
| 2.2 | **Código de invitación** de Servicios Sociales (opcional, nunca obligatorio). | No implementado. Lo haremos si el ayuntamiento lo quiere. | — |
| 6.5 | Que el voluntario lleve **tarjeta o chaleco municipal**. | La app enseña a la persona el **nombre** del voluntario que lleva su pedido. | Organizativo. |
| 6.8 | **Formación**: GoMad enseña la app y el ayuntamiento enseña el trato con mayores y la protección de datos. | — | Organizativo. |

### De la UFV (Centro de Emprendimiento)

| # | Qué hay que confirmar | Qué hay ahora |
|---|---|---|
| 1.1, S8 | **Forma jurídica** de GoMad (asociación, empresa, proyecto de la universidad…). | Las páginas legales dicen «proyecto de estudiantes de la UFV, todavía sin entidad constituida», con la forma jurídica marcada como pendiente. |
| 5.4 | **Cómo se cobra y qué impuestos hay** por la tarifa de cada pedido. | La tarifa está calculada (ver 5.5 en Hecho), pero no se cobra nada todavía. |
| 1.5 | **Nombre**: comprobar marca (OEPM y EUIPO), el dominio gomad.es y las tiendas, o pasar a «GoMad Ayuda». | Se usa «GoMad» y el correo gomadayuda@gmail.com. |

### De los dos (acuerdo de protección de datos)

| # | Qué hay que firmar | Qué hay ahora |
|---|---|---|
| S8, 10.1 | **Acuerdo de encargado del tratamiento.** Durante el piloto, el Ayuntamiento es el responsable de los datos y GoMad el encargado. | La política de privacidad dice que, **hasta que se firme**, el responsable es Rodrigo Lozano como persona física, y que después lo será el Ayuntamiento, con su DPO (dpo@galapagar.es). **Faltan** el NIF y el domicilio, que están marcados en amarillo en `privacidad.html` y `aviso-legal.html`. |
| 10.3 | **Qué ve cada uno**: el coordinador ve voluntarios, pedidos sin asignar o con incidencias, y estadísticas; Servicios Sociales, solo los avisos en los que figure como contacto; los financiadores, solo estadísticas anónimas. | Los voluntarios ya ven solo lo suyo (ver Hecho). Lo del coordinador está esperando el panel (ver No implementado). |
| S8 | **Aportación económica** del ayuntamiento. | — |

---

## 2. ⏳ No implementado todavía

### Necesita financiación (1.3: unos 700–1.000 € el primer año)

| # | Qué falta | Qué está preparado ya |
|---|---|---|
| S2, 5.1 | **Pago con Stripe**: reservar el importe en la tarjeta, que el voluntario pague con una tarjeta virtual limitada al pedido y cobrar solo lo del tique. **Sin esto no se puede lanzar la app** (5.1). | La IA ya estima el precio redondeado hacia arriba (`importeEstimado`). Ya se calculan la reserva (estimación + 20 %) y la tarifa. Cada persona tiene un identificador interno al que asociar su método de pago (S3). Ver `GoMad.Server/Reglas/Pricing.cs`. |
| 5.2, S7 | **Foto del tique** con revisión por IA, guardada en el historial. | — |
| 3.7 | Que el **máximo de 200 € por pedido** se cumpla de verdad. | Hoy solo se avisa a la persona si la estimación de la IA pasa de 200 €. Se podrá exigir cuando exista la reserva en la tarjeta. |
| 9.5 | **Transcripción de voz con OpenAI**, borrando el audio después. | Hoy transcribe el propio teléfono, y GoMad nunca recibe audio. |
| 4.1 | **IA que vigila patrones de alcohol** y avisa al coordinador. | Cada pedido ya guarda si lleva alcohol (`ContainsAlcohol`). |
| — | **IA de Claude** para interpretar los pedidos. | Lista: se activa con la variable `IA__ClaveApi`. Ver `docs/IA.md`. |
| 1.4, S10 | **Web informativa y dominio.** | La web actual (`GoMad.Server/wwwroot`) es solo interna y de pruebas. |

### Notificaciones (necesitan un servicio de avisos al móvil)

| # | Qué falta | Qué hay ahora |
|---|---|---|
| 4.6 | **Avisar al coordinador** si un pedido lleva 24 h sin que nadie lo acepte. | La lista del voluntario marca «⚠ lleva N horas esperando» a partir de las 24 h, y enseña antes los más antiguos. |
| 7.2 | **Avisos a los familiares**: inactividad e incidencias de entrega y, si la persona lo autoriza, también las entregas. | Las incidencias ya quedan anotadas en el pedido (tipo, hora, voluntario y nota), listas para avisar. |
| 7.3 | **Aviso de inactividad** (por defecto a los 7 días, ajustable por el familiar). | — |
| — | Avisar a la persona de que su pedido ha sido aceptado o entregado aunque tenga la app cerrada. | Con la app abierta ya se lo dice en voz alta: revisa el estado cada 2 minutos. |
| 9.2 | Alertas al equipo cuando el servidor falla. | Hay registros del servidor (las incidencias salen como aviso). |

### Panel de administración y coordinador

| # | Qué falta |
|---|---|
| 1.2, 6.6 | **Panel web.** Los 4 del equipo serían administradores de todo, y cada coordinador vería solo su municipio. Hoy los voluntarios se dan de alta en `appsettings.json` y hay que reiniciar el servidor. |
| 1.3, 2.5 | **Indicadores del piloto**: personas registradas y atendidas, pedidos hechos y entregados, tiempo medio de entrega, voluntarios activos, % entregado en menos de 48 h y % de usuarios con más de un pedido al mes. Los datos ya se guardan (hora de creación, de aceptación y de entrega, y quién lo lleva); falta la pantalla que los calcule. |
| 10.2 | **Estadísticas anónimas que se conserven** aunque alguien borre sus datos. Hoy, al borrar, desaparece todo. |
| 3.7 | **Suspender a una persona** por abuso, por parte del ayuntamiento o de GoMad. |
| 4.7 | **Mensajes entre la persona y el voluntario** dentro de la app. Hoy se llaman por teléfono. |

### Dejado para más adelante a propósito

| # | Qué | Por qué |
|---|---|---|
| S7, 4.6 | **Cancelar solo los pedidos** que llevan 48 h sin entregar, avisando a la persona y sin cobrarle. | Pediste no implantarlo todavía. El modelo ya tiene el estado «cancelado» y la hora de cancelación, así que añadirlo será poco trabajo. |
| S5, 4.9 | Pedidos programados y pedidos que se repiten. | No entran en el piloto. Ya existe «Pedir lo mismo otra vez». |
| 8.1–8.3 | **Teléfono de ayuda.** | Todavía no hay número. El botón está oculto y aparecerá en cuanto se ponga en `AppConfig.HelpPhoneNumber`. |
| 2.2 | Código de invitación. | Lo decide el ayuntamiento (ver arriba). |
| 11.1 | Más municipios. | Basta con añadirlos a `Municipios`. El sistema ya está pensado para varios. |

---

## 3. ✅ Hecho

### Quién puede usar GoMad y dónde

| # | Regla | Cómo funciona |
|---|---|---|
| S6, 2.1 | Solo los **códigos postales de Galapagar** durante el piloto: 28260 y 28420. | Lo comprueba el registro, y además el servidor rechaza cualquier pedido de otra zona. El mensaje es el que pediste: «GoMad todavía no está disponible en tu municipio. Revisa que el código postal sea correcto». Galapagar tiene el código de municipio **80634**. |
| S6, 3.1 | **Puede usarla cualquiera**, sin límite de edad ni requisitos. | El registro no pregunta nada más. |
| S3, 3.4, 3.5 | **Teléfono y dirección pueden repetirse.** Un familiar puede registrar la dirección de la persona mayor. | Cada registro tiene una clave secreta propia que genera y guarda el teléfono; el servidor solo guarda su huella. Así se sabe de quién es cada pedido sin depender del teléfono ni de la dirección. |
| 3.3 | **Piso y puerta.** (El campo «Cómo llegar» se quitó porque liaba más de lo que ayudaba.) | Campo nuevo en el registro y en «Mis datos». El voluntario los ve cuando acepta el pedido. |
| 3.6 | **Pedido escrito** como alternativa a la voz. | El cuadro de texto de la pantalla principal. |
| S4 | **Solo en español.** | — |

### Pedidos

| # | Regla | Cómo funciona |
|---|---|---|
| 4.1, 4.2 | **Productos excluidos**: tabaco, lotería y apuestas, bombonas de butano, medicamentos con receta y recados que no sean compras (banco, Correos, pagar recibos…). Los productos de farmacia sin receta sí se pueden pedir. | **Se quitan solos del pedido** y se avisa en voz alta: «He quitado el tabaco del pedido: se vende en estancos…». Si se escribe a mano y se envía, el servidor también lo quita y lo dice al confirmar el envío. Solo se rechaza si no queda nada más en el pedido. Ver `GoMad.Server/Reglas/ProductRules.cs`. |
| 4.1, 6.2 | **Alcohol**: se puede pedir, pero solo lo llevan voluntarios **mayores de edad**. | El pedido se marca como «contiene alcohol», y los menores no lo ven ni pueden aceptarlo. «Sin alcohol» y «0,0» no cuentan como alcohol. |
| 4.3 | **Tienda**: la que diga la persona o, si no dice ninguna, la más cercana del pueblo. | Se escribe en el pedido. Explicado en el aviso legal. |
| 4.4 | Si un producto no está, se busca en **otra tienda** o se deja fuera. Si se pasa de lo reservado, se dejan productos. | Explicado en el aviso legal (lo aplica el voluntario). |
| 4.5 | Se puede **pedir a cualquier hora**, y la app **dice cuándo esperar** la entrega. | Al enviar el pedido, el servidor responde con la frase adecuada según el horario: «normalmente llega hoy o mañana», o «a partir de mañana a las 9:00» o «del lunes». |
| 4.7 | La persona puede **cancelar mientras ningún voluntario lo haya aceptado**. Después, tiene que hablar con el voluntario. | Botón «Cancelar este pedido» en «Mis pedidos», que solo aparece mientras se puede cancelar. |
| 4.8, 6.3 | **Un voluntario por pedido**: se lo queda el primero que pulsa **«Lo llevo yo»**. | Si dos lo pulsan a la vez, solo uno lo consigue y el otro recibe «Otro voluntario ya lleva este pedido». Probado con aceptaciones simultáneas. |
| — | El voluntario que **ya no puede llevar un pedido** lo devuelve a la lista. | Botón «Ya no puedo llevarlo». |
| 3.7 | **Sin límite de pedidos** por persona. | Solo hay un freno contra abusos de máquinas: 10 pedidos por minuto desde la misma conexión. |
| 5.5, S1 | **Tarifa por pedido**: Stripe (1,5 % + 0,25 €) más 0,50 € de mantenimiento. | Calculada, todavía sin cobrar: en una compra de 20 € salen 1,07 €. Se cambia en `appsettings.json` → `Pagos`. |

### Seguimiento del pedido

| # | Regla | Cómo funciona |
|---|---|---|
| 6.5 | La persona **ve el nombre del voluntario** que lleva su pedido. | En «Mis pedidos» y en la pantalla principal: «🙋 Lucía te lo lleva». |
| — | La persona sabe **en qué estado** está su pedido. | La pantalla principal lo revisa cada 2 minutos y anuncia en voz alta los cambios: aceptado, entregado o cancelado. |
| 6.9 | Se cuentan los **pedidos entregados y las horas** de cada voluntario. | Aparece arriba en su pantalla. El cálculo está pendiente de que el ayuntamiento lo confirme (ver arriba). |

### Voluntarios y entrega

| # | Regla | Cómo funciona |
|---|---|---|
| 10.3 | Los voluntarios **solo ven los datos personales de los pedidos que aceptan**: dirección, teléfono y lista. | Antes de aceptar ven solo la lista de la compra, el código postal y cuánto lleva esperando. Al aceptar ven nombre, teléfono, dirección, piso y contactos de emergencia. |
| 6.4, S9 | **Entrega en mano en la puerta**, nunca en el suelo, y protocolo ante problemas. | El botón «Entregado» recuerda «entregado en mano». El protocolo guiado del botón «Problema en la entrega» es **provisional** (ver arriba). |
| 6.1, 6.6 | Solo entran los **voluntarios dados de alta**, siempre en su municipio. | Cada voluntario tiene usuario, contraseña y código de municipio, y una sesión de 12 horas. |

### Contactos de emergencia

| # | Regla | Cómo funciona |
|---|---|---|
| 7.1, S10 | **Contactos de emergencia en la app** antes de lanzarla. | Pantallas nuevas en la app: «Mis contactos de emergencia», donde la persona ve su código GoMad y acepta o quita contactos, y «Soy contacto de emergencias», donde el familiar pide serlo sin registrarse. Antes solo estaba en la web. |

### Datos y privacidad

| # | Regla | Cómo funciona |
|---|---|---|
| S7, 10.2 | **El historial se guarda mientras se use la app** y se borra entero al borrar los datos. | Ya no hay borrado a los 30 días. «Borrar mis datos» borra en el servidor todos los pedidos de esa persona, su código GoMad y sus contactos. Las solicitudes de contacto rechazadas se borran a los 30 días. |
| S7, 9.5 | **No se guarda el audio.** | GoMad nunca recibe audio: el teléfono lo convierte en texto. |
| S8, 10.1 | Privacidad con el **responsable provisional**, el correo **gomadayuda@gmail.com** y el **DPO del ayuntamiento**. | `privacidad.html`, `aviso-legal.html` y `borrar-datos.html` están actualizadas, y `docs/legal/` también. |
| 10.4 | **Sin encuestas en la app.** | La encuesta de satisfacción del final del piloto (1.3) se hará fuera de la app. |
| 8.1 | **Sin teléfono de ayuda**: el botón está oculto. | Aparece solo en cuanto se configura un número. |

---

## Antes de la prueba con usuarios reales

1. **Probar la app en un móvil Android** (2.6). Compila, pero las pantallas nuevas no se han probado en un teléfono:
   - voluntario: aceptar un pedido, devolverlo, el protocolo de problemas y el resumen;
   - contactos de emergencia, tanto la pantalla de la persona como la del familiar;
   - cancelar un pedido;
   - el estado del pedido con el nombre del voluntario.
2. Rellenar en `appsettings.json` el **teléfono del coordinador** y las **cuentas reales** de los voluntarios que dé
   de alta el ayuntamiento.
3. Completar el NIF y el domicilio en las páginas legales (están en amarillo).
4. **Stripe** (5.1): sin pago en la app no se lanza.
