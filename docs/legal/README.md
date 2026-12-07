# Legal y privacidad: qué hay y qué falta

> ⚠ Estos documentos son **borradores de partida**, no asesoramiento jurídico. Antes de lanzar, que los revise
> alguien que sepa de protección de datos. Muchas universidades, colegios de abogados y fundaciones del tercer
> sector lo hacen gratis o barato para asociaciones.

GoMad trata **datos de salud** (las medicinas que pide alguien revelan su salud) de **personas vulnerables**
(mayores, dependientes). Para el RGPD es la combinación que más obligaciones tiene: por eso hay más trabajo que en
una app normal.

## 1. Lo que ya está hecho en la app y el servidor

| Obligación | Dónde |
|---|---|
| Política de privacidad pública (RGPD art. 13), con URL para las tiendas | `GoMad.Server/wwwroot/privacidad.html` → `https://<servidor>/privacidad.html` |
| Aviso legal (LSSI art. 10) y condiciones de uso | `wwwroot/aviso-legal.html` |
| Página para pedir el borrado de datos (la exige Google Play) | `wwwroot/borrar-datos.html` |
| Consentimiento **explícito** para datos de salud (art. 9.2.a), con enlace a la política | Casilla del registro (app y web) |
| «Borrar mis datos» en la propia app (derecho de supresión, art. 17) | «Mis datos» (app y web) → `POST /pedidos/borrar` y `DELETE /contactos/beneficiarios/{id}` |
| Plazos de conservación aplicados solos (art. 5.1.e) | `RetentionService`: pedidos mientras exista la cuenta (0 = sin plazo), contactos rechazados 30 días; sección `Privacidad` de `appsettings.json` |
| Sin cookies, sin analítica, sin publicidad: no hace falta banner de cookies | — |
| Minimización: a la IA solo le llega el texto del pedido; nunca se guarda el audio | `docs/IA.md` |
| Seguridad: HTTPS, contraseñas y claves con hash, cada voluntario solo ve su municipio | Servidor |
| «GoMad no es un servicio de emergencias: llama al 112» | Aviso legal y diálogo de «Llamar para pedir ayuda» |

## 2. Rellenar antes de publicar (5 minutos)

Buscad `[` en los tres `.html` de `wwwroot/`: lo que falta está **resaltado en amarillo**.

- [ ] Nombre de la entidad, NIF, domicilio, registro de asociaciones, correo de privacidad, teléfono.
- [ ] Proveedores reales (Google Cloud si se usa Firestore; Anthropic **solo si** se activa la IA; si no, borrad
      esa línea).
- [ ] Fecha de publicación.
- [ ] **Cómo se paga la compra** y **cómo se recogen las medicinas con receta** (ver punto 4): son decisiones
      vuestras, no se pueden inventar.

Si cambiáis los plazos de `appsettings.json → Privacidad`, cambiad también la tabla del punto 6 de la política.

## 3. Documentos internos que exige el RGPD (no se publican)

- [ ] **Registro de actividades de tratamiento** (art. 30). Obligatorio aunque seáis pocos, porque tratáis datos
      de salud. Borrador: [registro-actividades-tratamiento.md](registro-actividades-tratamiento.md).
- [ ] **Evaluación de impacto (EIPD)** (art. 35). La lista de la AEPD la exige cuando se juntan datos de salud y
      personas vulnerables, que es vuestro caso. Borrador: [evaluacion-impacto.md](evaluacion-impacto.md).
      La AEPD tiene una herramienta gratuita, **«Gestiona EIPD»**, que os guía.
- [ ] **Contratos de encargado del tratamiento** (art. 28) con cada proveedor que toque datos. Con Google Cloud y
      Anthropic basta con aceptar su *Data Processing Addendum* desde la consola de cada uno. Guardad una copia.
- [ ] **Compromiso de confidencialidad** firmado por **cada voluntario** antes de darle acceso (ven nombres,
      direcciones, teléfonos y medicinas). Va dentro del acuerdo de voluntariado: [acuerdo-voluntariado.md](acuerdo-voluntariado.md).
- [ ] **Procedimiento ante brechas de seguridad** (arts. 33-34): ver punto 5.
- [ ] **Delegado de Protección de Datos (DPD)**: probablemente no es obligatorio al empezar, pero si crecéis
      (muchos municipios, muchos usuarios) tratar datos de salud «a gran escala» lo haría obligatorio. Revisadlo
      con quien os asesore.

## 4. Lo que quizá no habíais pensado

### Ley 45/2015 del Voluntariado (obligatoria al tener voluntarios)
- [ ] **Acuerdo de incorporación por escrito** con cada voluntario (art. 12): borrador en
      [acuerdo-voluntariado.md](acuerdo-voluntariado.md).
- [ ] **Seguro obligatorio** de accidentes y de responsabilidad civil para los voluntarios (art. 10). Los
      voluntarios van en coche o andando por la calle y entran en casas de personas mayores: sin seguro, un
      accidente lo pagaría la asociación. Hay pólizas para entidades de voluntariado desde unas decenas de euros al
      año por persona; preguntad a la plataforma de voluntariado de vuestra comunidad.
- [ ] **Registro de voluntarios** (altas, bajas, actividad) y **certificado** de la actividad realizada si lo piden.
- [ ] La entidad tiene que estar **constituida legalmente** (asociación inscrita, con NIF) para ser el
      «responsable» que aparece en la política y para firmar con proveedores y tiendas de apps.

### Dinero
- [ ] ¿Quién adelanta el dinero de la compra? Si lo hace el voluntario, hace falta un procedimiento claro:
      importe máximo, entrega del **tique**, cobro a la entrega y qué pasa si la persona no paga. Si GoMad cobra
      algo, cambian las obligaciones fiscales y de consumo.
- [ ] Nunca pedir ni guardar tarjetas, PIN o claves bancarias de los usuarios.

### Medicinas
- [ ] Recoger medicamentos **con receta** para otra persona suele exigir su tarjeta sanitaria o su código de receta
      electrónica, y las normas cambian según la comunidad autónoma. Hablad con el **Colegio de Farmacéuticos**
      de vuestra provincia: algunos tienen acuerdos con entidades de voluntariado. Hace falta un procedimiento
      para custodiar y devolver la tarjeta.
- [ ] Los voluntarios **no aconsejan** sobre medicamentos (ya está en el aviso legal).

### Seguridad de las personas
- [ ] Las personas mayores son objetivo habitual de estafas («vengo de parte de…»). Conviene que el voluntario
      lleve una **acreditación** de GoMad y que la persona sepa cómo comprobarla (por ejemplo, el voluntario le
      llama desde un número conocido antes de ir).
- [ ] Qué hacer si un voluntario detecta que la persona está mal (no abre, se ha caído…): llamar al 112 y avisar
      a sus contactos de emergencia. Escribidlo en el acuerdo de voluntariado y explicadlo en la formación.
- [ ] **Certificado de delitos de naturaleza sexual**: solo es obligatorio si hay contacto habitual con menores.
      No es vuestro caso, pero algunas entidades lo piden igualmente como buena práctica.

### Tiendas de apps
- [ ] Formulario de **Seguridad de los datos** (Google Play) y **Privacidad de la app** (Apple): tiene que
      coincidir con la política de privacidad. Ver [../PUBLICACION.md](../PUBLICACION.md).
- [ ] Si un día se activa la IA, actualizad la política (punto 4) **antes** de activarla.

### Accesibilidad
- No es obligatoria por ley para una asociación privada, pero GoMad ya cumple los criterios WCAG AA (README,
  «Accesibilidad»). Podéis publicar una **declaración de accesibilidad** como valor añadido para subvenciones.

## 5. Si hay una brecha de seguridad

Una brecha es cualquier pérdida, robo o acceso indebido a datos personales: un móvil de voluntario robado con la
sesión abierta, una contraseña filtrada, un fallo que deja ver pedidos de otro municipio…

1. **Contenerla ya**: cambiar contraseñas, quitar el acceso al voluntario afectado y corregir el fallo. Al quitar
   a un voluntario de `Voluntarios` y reiniciar el servidor, sus sesiones abiertas dejan de valer al momento,
   también en el móvil robado. Cambiarle solo la contraseña **no** cierra la sesión ya abierta: hay que quitarlo,
   reiniciar y volver a darlo de alta con la contraseña nueva.
2. **Apuntarla** siempre en un registro interno de brechas: qué pasó, qué datos, a cuántas personas, qué se hizo.
3. **Notificar a la AEPD en 72 horas** (sede.aepd.es) salvo que sea improbable que suponga un riesgo. Con datos
   de salud de personas mayores, lo prudente es notificar.
4. **Avisar a las personas afectadas** si el riesgo es alto, con un lenguaje claro: llamarlas por teléfono
   suele ser lo mejor para este público.

## 6. Mantenerlo al día

- Al cambiar qué datos se recogen, quién los ve o qué proveedores se usan: actualizad la política, el registro de
  actividades y la ficha de las tiendas, y **avisad en la app** (la política lo promete).
- Revisadlo todo una vez al año.
