# Preguntas abiertas sobre GoMad

Este documento recoge lo que el código no responde: cómo funciona GoMad en el día a día, quién hace cada cosa y
qué pasa en los casos difíciles. Con vuestras respuestas podré ajustar la app a cómo trabajáis de verdad, en lugar
de a lo que yo he supuesto.

**Cómo rellenarlo**
- Escribid la respuesta debajo de cada pregunta, en la línea `**Respuesta:**`. Vale con una frase.
- «No lo sabemos todavía» también es una respuesta útil: así sé que es una decisión pendiente y no la doy por cerrada.
- No hace falta responderlo todo de una vez. Empezad por las marcadas con 🔴.

| Marca | Cuándo hace falta saberlo |
|---|---|
| 🔴 | Antes de empezar el piloto en Galapagar |
| 🟡 | Antes de publicar en las tiendas o de recibir la financiación |
| ⚪ | Más adelante; ayuda a orientar el diseño |

---

## 0. Lo que he dado por hecho

Son suposiciones que ya están en el código o en los textos legales. Marcad las que sean falsas y corregidlas.

| # | Suposición | ¿Es correcta? |
|---|---|---|
| S1 | El servicio es **gratis** para la persona: solo paga lo que compra. | |
| S2 | El voluntario **adelanta el dinero** y la persona se lo devuelve en efectivo al recibir la compra. | |
| S3 | Cada teléfono corresponde a **una sola persona** usuaria. | |
| S4 | Solo se usa en **español**. | |
| S5 | Un pedido es **la compra de un día**: se entrega en unas horas, no se programa para otro día. | |
| S6 | Cualquier persona puede registrarse sin que nadie compruebe quién es; solo se exige que haya voluntarios en su código postal. | |
| S7 | Los pedidos se borran a los **30 días**, entregados o no. | |
| S8 | GoMad será una **asociación sin ánimo de lucro**, responsable de los datos (los textos legales están escritos así). | |
| S9 | Los voluntarios **no entran** en casa de la persona: entregan en la puerta. | |
| S10 | La versión **web** y la **app** deben hacer lo mismo. Hoy no es así: los contactos de emergencia solo existen en la web. | |

---

## 1. La entidad y el proyecto

**1.1** 🔴 ¿GoMad está constituida ya como asociación (u otra forma jurídica)? Si no, ¿cuándo y en qué registro?
*Por qué: hace falta para rellenar la política de privacidad y el aviso legal, para la cuenta de organización de Google Play y para el seguro de voluntariado.*

**Respuesta:**

**1.2** 🟡 ¿Quiénes formáis el equipo y qué hace cada uno? (desarrollo, coordinación, relación con el ayuntamiento, redes…)
*Por qué: para saber quién debe poder entrar en un futuro panel de coordinación y con qué permisos.*

**Respuesta:**

**1.3** 🟡 ¿Qué ayuda económica estáis pidiendo? Indicad organismo, importe aproximado, plazos y **qué hay que justificar** (número de personas atendidas, entregas, informes…).
*Por qué: si la subvención pide ciertos indicadores, conviene que la app los recoja desde el primer día del piloto.*

**Respuesta:**

**1.4** 🟡 ¿Qué espera la ayuda que hagáis con el dinero, además de lo ya planificado (servidores, IA, notificaciones, Stripe, tiendas)?

**Respuesta:**

**1.5** ⚪ ¿Habéis comprobado que el nombre «GoMad» se puede usar (marca registrada, dominio, nombre en las tiendas)?

**Respuesta:**

---

## 2. El piloto de Galapagar

**2.1** 🔴 El servidor tiene configurados San Esteban de Gormaz y Madrid, pero no Galapagar. ¿Qué códigos postales debe cubrir el piloto? ¿Incluye urbanizaciones o pedanías con otro código postal?

**Respuesta:**

**2.2** 🔴 ¿Colabora el ayuntamiento o los servicios sociales de Galapagar? ¿Os van a derivar personas o las buscáis vosotros?
*Por qué: si las derivan los servicios sociales, el registro podría hacerse con un código de invitación en lugar de estar abierto a cualquiera.*

**Respuesta:**

**2.3** 🔴 ¿Cuántas personas usuarias y cuántos voluntarios esperáis al principio? ¿Y al acabar el piloto?

**Respuesta:**

**2.4** 🔴 ¿Quién instala la app a las personas mayores y les enseña a usarla? ¿Habrá sesiones presenciales (centro de mayores, parroquia, en su casa)?
*Por qué: si siempre hay alguien delante en el registro, el formulario puede pedir más datos (piso, cómo llegar) sin asustar.*

**Respuesta:**

**2.5** 🟡 ¿Cómo sabréis que el piloto ha ido bien? Dad dos o tres cifras o hechos concretos («80 % de pedidos entregados en el día», «30 personas que repiten»…).

**Respuesta:**

**2.6** 🟡 Para la prueba cerrada de Google Play hacen falta 12 testers durante 14 días seguidos. ¿Tienen esas personas móviles Android con cuenta de Google? ¿Cuántas tienen iPhone?

**Respuesta:**

---

## 3. Las personas que piden

**3.1** 🔴 ¿Quién puede usar GoMad? ¿Hay algún requisito (edad, dependencia, vivir sola, ingresos) o lo puede usar cualquiera?

**Respuesta:**

**3.2** 🔴 ¿Qué hacemos con quien **no tiene smartphone** o no sabe usarlo? ¿Llama por teléfono a alguien que apunta el pedido? ¿Quién atiende ese teléfono?

**Respuesta:**

**3.3** 🔴 La dirección se pide solo como código postal y calle. ¿Hace falta algo más para encontrar la casa (piso, urbanización, «la casa del portón verde», cómo llamar)?

**Respuesta:**

**3.4** 🟡 ¿Puede haber varias personas en la misma casa usando GoMad (un matrimonio)? ¿Un solo registro o uno por persona?

**Respuesta:**

**3.5** 🟡 ¿Puede un familiar hacer pedidos **en nombre** de la persona desde su propio móvil?

**Respuesta:**

**3.6** ⚪ ¿Hay personas usuarias con dificultades para hablar o que hablan otro idioma (inglés, rumano, árabe…)?

**Respuesta:**

**3.7** ⚪ ¿Hay que limitar cuánto puede pedir una persona (pedidos por semana, volumen)? ¿Qué hacemos si alguien abusa del servicio?

**Respuesta:**

---

## 4. Los pedidos

**4.1** 🔴 ¿Qué se puede pedir y qué no? Por ejemplo: alcohol, tabaco, lotería, bombonas de butano, cosas pesadas (garrafas de agua, sacos de pienso), recados que no son compras (correos, banco).

**Respuesta:**

**4.2** 🔴 **Medicamentos con receta.** Para recoger una receta electrónica, el voluntario necesita la tarjeta sanitaria de la persona. ¿Se va a hacer? ¿Cómo se entrega y devuelve la tarjeta? ¿Hay acuerdo con alguna farmacia?
*Por qué: es lo más delicado del proyecto, tanto en lo legal como en la confianza. Hoy el aviso legal lo deja «[A DEFINIR]».*

**Respuesta:**

**4.3** 🔴 ¿En qué tienda se compra? ¿La elige la persona («en el Día de la plaza»), el voluntario, o hay tiendas colaboradoras?

**Respuesta:**

**4.4** 🔴 Si un producto **no está** o está mucho más caro, ¿qué hace el voluntario: llama, lo sustituye por otro parecido o no lo trae?

**Respuesta:**

**4.5** 🔴 ¿En qué plazo se entrega un pedido? ¿Qué días y horas funciona el servicio? ¿Qué le decimos a quien pide un domingo a las 22:00?

**Respuesta:**

**4.6** 🔴 ¿Qué pasa con un pedido que **nadie recoge**? Hoy se queda pendiente hasta que se borra a los 30 días sin avisar a nadie. ¿A partir de cuántas horas alguien debería enterarse y llamar a la persona?

**Respuesta:**

**4.7** 🟡 ¿Puede la persona **cancelar o cambiar** un pedido ya enviado? ¿Hasta cuándo?

**Respuesta:**

**4.8** 🟡 ¿Un pedido lo lleva siempre un solo voluntario, o se puede repartir (uno va a la farmacia y otro al súper)?

**Respuesta:**

**4.9** ⚪ ¿Interesan pedidos que se repiten («el pan todos los días», «la compra de los lunes»)?

**Respuesta:**

---

## 5. El dinero

**5.1** 🔴 Hoy, sin Stripe, ¿cómo se paga la compra? ¿Adelanta el voluntario? ¿Efectivo, Bizum? ¿Hay un límite de lo que un voluntario puede adelantar?

**Respuesta:**

**5.2** 🔴 ¿Qué se hace con el **ticket**? ¿Se entrega a la persona, se le hace una foto, se guarda en algún sitio?
*Por qué: es la mejor protección del voluntario si hay un desacuerdo («me cobró de más»).*

**Respuesta:**

**5.3** 🔴 ¿Y si la persona no puede o no quiere pagar al recibir la compra?

**Respuesta:**

**5.4** 🟡 Con Stripe, ¿quién cobra: la asociación (y luego paga a la tienda o reembolsa al voluntario) o la tienda directamente? ¿Pagará la persona mayor con tarjeta en la app o lo hará un familiar?
*Por qué: cambia por completo el diseño de los pagos y las obligaciones fiscales de la asociación.*

**Respuesta:**

**5.5** 🟡 ¿Cobrará GoMad algo por el servicio (cuota, donativo voluntario, propina para gastos)?

**Respuesta:**

**5.6** 🟡 La Ley del Voluntariado obliga a **reembolsar los gastos** del voluntario (gasolina, aparcamiento). ¿Cómo lo vais a hacer?

**Respuesta:**

---

## 6. Los voluntarios

**6.1** 🔴 ¿Cómo se capta y se elige a un voluntario? ¿Hay entrevista? ¿Pedís **certificado de antecedentes penales**?
*Por qué: van a casas de personas vulnerables, con su dirección y teléfono. No es obligatorio por ley en este caso, pero es lo primero que preguntan las familias y los ayuntamientos.*

**Respuesta:**

**6.2** 🔴 ¿Hay edad mínima? ¿Pueden ser voluntarios menores de 18 con autorización?

**Respuesta:**

**6.3** 🔴 ¿Cómo se reparten hoy los pedidos entre voluntarios? ¿Un grupo de WhatsApp, turnos, el primero que lo ve?
*Por qué: decide cómo debe funcionar «Lo llevo yo» y si hacen falta turnos en la app.*

**Respuesta:**

**6.4** 🔴 Si al entregar el voluntario encuentra a la persona **mal** (caída, confusa, no abre la puerta pero se la esperaba), ¿qué debe hacer? ¿Hay un protocolo escrito?
*Por qué: es la situación más grave que puede pasar, y la app podría guiarle paso a paso (112, contacto de emergencia, coordinador).*

**Respuesta:**

**6.5** 🔴 ¿Cómo se identifica el voluntario en la puerta (carné, chaleco, la persona ya le conoce)?

**Respuesta:**

**6.6** 🟡 ¿Quién da de alta y de baja a los voluntarios? ¿Con qué frecuencia cambian? ¿Hay un coordinador por municipio?

**Respuesta:**

**6.7** 🟡 ¿Los voluntarios van a pie, en coche o en bici? ¿Hay un peso o distancia máximos razonables?

**Respuesta:**

**6.8** 🟡 ¿Tienen que hacer alguna formación antes de empezar (trato con personas mayores, protección de datos)?

**Respuesta:**

**6.9** ⚪ ¿Queréis reconocer de alguna forma a los voluntarios (horas acumuladas, certificado de voluntariado)?

**Respuesta:**

---

## 7. Contactos de emergencia y familias

**7.1** 🔴 Los contactos de emergencia solo existen en la versión web. ¿Los queréis también en la app del móvil?

**Respuesta:**

**7.2** 🟡 ¿Qué debe ver o recibir un familiar: cada pedido, solo las incidencias o solo el aviso si la persona deja de pedir?

**Respuesta:**

**7.3** 🟡 ¿Cuántos días sin pedir son «preocupantes»? Depende de cada persona: ¿lo configura la familia, el coordinador o es igual para todos?

**Respuesta:**

**7.4** ⚪ ¿Y si la persona no tiene a nadie? ¿Puede ser el contacto el propio coordinador o los servicios sociales?

**Respuesta:**

---

## 8. El teléfono de ayuda

**8.1** 🔴 El botón «Llamar para pedir ayuda» necesita un número real. ¿De quién es (móvil de un coordinador, línea de la asociación)? ¿En qué horario se atiende?

**Respuesta:**

**8.2** 🔴 ¿Para qué se usa esa llamada: dudas con la app, pedir por teléfono, quejas, todo?

**Respuesta:**

**8.3** 🟡 Fuera de horario, ¿qué oye quien llama? (buzón, mensaje grabado, desvío)

**Respuesta:**

---

## 9. La app y la tecnología

**9.1** 🔴 ¿Cuál es la versión **principal**: la web o la app del móvil? Mantener las dos con las mismas funciones duplica el trabajo.
*Por qué: si la web instalable basta para el piloto, conviene centrar en ella las funciones nuevas y dejar la app nativa para las tiendas.*

**Respuesta:**

**9.2** 🟡 ¿Quién va a mantener el código y el servidor cuando todo esté en marcha? ¿Quién recibe los avisos si el servidor se cae un sábado?

**Respuesta:**

**9.3** 🟡 ¿Tenéis ya dominio (por ejemplo `gomad.es`) y un correo de la asociación?

**Respuesta:**

**9.4** ⚪ ¿Habéis probado la app con personas mayores reales? ¿Qué les costó más?

**Respuesta:**

**9.5** ⚪ La transcripción de voz del navegador envía el audio a Google, Apple o Microsoft. ¿Os parece aceptable o preferís que, con financiación, se haga con un proveedor contratado por vosotros?

**Respuesta:**

---

## 10. Datos y privacidad

**10.1** 🔴 ¿Quién será el **responsable de privacidad** (la persona que contesta a «quiero mis datos» o «borradme»)? ¿Con qué correo?

**Respuesta:**

**10.2** 🟡 ¿Os sirven los 30 días de conservación de los pedidos? Para justificar la subvención quizá necesitéis cifras de todo el año. Se pueden guardar sin datos personales, pero hay que decidirlo antes.

**Respuesta:**

**10.3** 🟡 ¿Va a acceder a los datos alguien más (ayuntamiento, servicios sociales, la entidad que financia)? ¿A qué datos?

**Respuesta:**

**10.4** ⚪ ¿Podemos pedir a las personas usuarias que valoren el servicio o que respondan una encuesta corta para el informe del piloto?

**Respuesta:**

---

## 11. Futuro

**11.1** ⚪ Después de Galapagar, ¿adónde queréis ir: más pueblos de la sierra de Madrid, la provincia, toda España?

**Respuesta:**

**11.2** ⚪ ¿Os interesa colaborar con supermercados que ya reparten a domicilio, con farmacias o con entidades como Cruz Roja o Cáritas, en lugar de que todo dependa de voluntarios?

**Respuesta:**

**11.3** ⚪ ¿Hay algo que GoMad **no** deba ser nunca (una empresa de reparto, una app de pago, un servicio de compañía)?

**Respuesta:**

---

## 12. Lo que no he preguntado

Si hay algo importante del proyecto que no aparece aquí, escribidlo:

**Respuesta:**
