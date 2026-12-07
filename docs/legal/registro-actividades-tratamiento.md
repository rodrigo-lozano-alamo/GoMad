# Registro de actividades de tratamiento (RGPD art. 30)

> Documento interno. No se publica, pero hay que tenerlo y enseñarlo si la AEPD lo pide. Rellenad lo que está
> entre corchetes y actualizadlo cuando cambie algo.

**Responsable:** [NOMBRE DE LA ENTIDAD], NIF [NIF], [DOMICILIO]. Contacto de privacidad: [CORREO DE PRIVACIDAD].
**Delegado de Protección de Datos:** [no designado / nombre y contacto].
**Fecha de la última revisión:** [FECHA].

---

## Actividad 1: Gestión de pedidos de las personas usuarias

| | |
|---|---|
| **Finalidad** | Recibir pedidos de compra y medicinas, mostrarlos a los voluntarios del municipio y entregarlos a domicilio. |
| **Base jurídica** | Consentimiento (art. 6.1.a) y prestación del servicio solicitado (art. 6.1.b). Datos de salud: consentimiento explícito (art. 9.2.a). |
| **Interesados** | Personas mayores o con movilidad reducida que hacen pedidos. |
| **Categorías de datos** | Identificativos y de contacto (nombre, teléfono, dirección postal). Contenido de los pedidos. **Categoría especial: datos de salud** (medicamentos que puedan figurar en el pedido). Identificador GoMad. |
| **Destinatarios** | Voluntarios del municipio (personas autorizadas por el responsable, con compromiso de confidencialidad). Encargados: proveedor de alojamiento [Google Cloud / Firebase]; [Anthropic, solo si se activa la interpretación con IA]. |
| **Transferencias internacionales** | Posibles accesos desde EE. UU. por los encargados, amparados en el Marco de Privacidad de Datos UE-EE. UU. o en cláusulas contractuales tipo. |
| **Plazo de supresión** | Pedidos: 30 días desde la entrega, o 30 días desde su creación si no se entregan (borrado automático). Identificador GoMad: hasta que la persona lo borre. |
| **Medidas de seguridad** | HTTPS; acceso de voluntarios con usuario, contraseña (hash PBKDF2) y municipio; cada voluntario solo ve su municipio; sesiones de 12 h; claves de las personas solo en hash (SHA-256); límite de peticiones; reglas de Firestore que impiden el acceso directo; borrado automático; registro de brechas. |

## Actividad 2: Contactos de emergencia

| | |
|---|---|
| **Finalidad** | Que los voluntarios puedan avisar a familiares o vecinos de una persona usuaria. |
| **Base jurídica** | Consentimiento de la persona usuaria (al aceptar) y del contacto (al enviar la solicitud) (art. 6.1.a). |
| **Interesados** | Familiares, vecinos o amigos de las personas usuarias. |
| **Categorías de datos** | Nombre y teléfono. Estado de la solicitud. |
| **Destinatarios** | La persona usuaria; voluntarios de su municipio (solo los contactos aceptados). Encargado: proveedor de alojamiento. |
| **Plazo de supresión** | Aceptados: hasta que la persona usuaria los quite o borre sus datos. Rechazados: 30 días (borrado automático). |
| **Medidas de seguridad** | Las de la actividad 1. Identificador GoMad aleatorio (31⁸ combinaciones) y clave secreta por solicitud. |

## Actividad 3: Gestión del voluntariado

| | |
|---|---|
| **Finalidad** | Dar de alta y gestionar a los voluntarios, su acceso a la app y su seguro; cumplir la Ley 45/2015. |
| **Base jurídica** | Acuerdo de incorporación (art. 6.1.b); obligaciones legales de la Ley 45/2015 (art. 6.1.c). |
| **Interesados** | Voluntarios. |
| **Categorías de datos** | Identificativos y de contacto; usuario y contraseña (hash); municipios; datos necesarios para el seguro; [DNI, si lo pide el seguro]. |
| **Destinatarios** | Compañía aseguradora; encargado de alojamiento; administraciones públicas si lo exige la ley. |
| **Plazo de supresión** | Mientras dure la colaboración y, después, los plazos de prescripción de responsabilidades. |
| **Medidas de seguridad** | Contraseñas en hash; credenciales fuera del repositorio de código; acceso restringido a la junta. |

## Actividad 4: Seguridad del servicio

| | |
|---|---|
| **Finalidad** | Proteger el servicio frente a abusos (límite de peticiones) y diagnosticar fallos (registros técnicos). |
| **Base jurídica** | Interés legítimo (art. 6.1.f). |
| **Interesados** | Cualquier persona que use la app o la web. |
| **Categorías de datos** | Dirección IP, fecha y hora, ruta solicitada. |
| **Destinatarios** | Encargado de alojamiento. |
| **Plazo de supresión** | IP para el límite de peticiones: 1 minuto, en memoria. Registros técnicos: [30 días, según la configuración del alojamiento]. |
