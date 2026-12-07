// GoMad web: la misma app que la versión MAUI (MiPrimerProyecto), pero en el navegador.
// Usa la API del propio servidor, así que funciona igual en localhost:8080 o detrás de un túnel.
// Los datos de la persona y su historial se guardan en este navegador (localStorage), como en el teléfono.
"use strict";

const CONFIG = {
  // Igual que AppConfig.HelpPhoneNumber de la app. Vacío = todavía no hay teléfono de ayuda (pregunta 8.1) y el
  // botón «Llamar para pedir ayuda» no se enseña.
  helpPhoneNumber: "",
  speechCulture: "es-ES",
  deliveryCountry: "España",
  // Rutas relativas: valen tanto en la raíz como bajo cualquier URL de túnel.
  ordersApi: "pedidos",
  contactsApi: "contactos",
};

const KEYS = {
  profile: "gomad.profile",
  orders: "gomad.orders",
  volunteerSession: "gomad.volunteerSession", // { token, usuario, municipio, nombreMunicipio }
  beneficiary: "gomad.beneficiary",   // { id, token }: identificador GoMad de esta persona.
  helperRequests: "gomad.helperRequests", // Solicitudes enviadas como contacto de emergencias.
  voice: "gomad.voice",               // Avisos por voz sí/no.
  clientKey: "gomad.clientKey",       // Clave secreta de este navegador: demuestra que los pedidos son suyos.
};
const MAX_STORED_ORDERS = 200;

const $ = (id) => document.getElementById(id);

// ───────────── Almacenamiento local ─────────────

function readJson(key, fallback) {
  try {
    const value = JSON.parse(localStorage.getItem(key));
    return value ?? fallback;
  } catch {
    return fallback;
  }
}

function writeJson(key, value) {
  try {
    localStorage.setItem(key, JSON.stringify(value));
    return true;
  } catch {
    return false; // Modo privado o almacenamiento lleno.
  }
}

const loadProfile = () => readJson(KEYS.profile, null);
const loadOrders = () => readJson(KEYS.orders, []);

function saveOrders(orders) {
  // Se descartan los más antiguos, pero nunca uno que aún no se ha enviado.
  while (orders.length > MAX_STORED_ORDERS) {
    const last = orders.map((o) => !o.pending).lastIndexOf(true);
    if (last < 0) break;
    orders.splice(last, 1);
  }
  return writeJson(KEYS.orders, orders);
}

// ───────────── Utilidades ─────────────

const collapse = (s) => (s || "").split(" ").filter(Boolean).join(" ").trim();
const digitsOf = (s) => (s || "").replace(/\D/g, "");

function validateProfile(p) {
  if (p.name.length < 2) return ["name", "Escribe tu nombre."];
  if (digitsOf(p.phone).length < 9) return ["phone", "Escribe tu teléfono (al menos 9 números)."];
  if (/[^\d +\-.()]/.test(p.phone)) return ["phone", "El teléfono solo puede tener números."];
  if (!/^\d{5}$/.test(p.postalCode)) return ["postal", "El código postal debe tener 5 números."];
  if (p.street.length < 3) return ["street", "Escribe la calle donde vives."];
  if ((p.floor || "").length > 40) return ["floor", "El piso y la puerta son demasiado largos."];
  return null;
}

/** «Calle Real 5, 2º B» (como AddressDisplay de la app). */
const addressOf = (p) => `${p.street}${p.floor ? ", " + p.floor : ""}`;

/**
 * Clave secreta de este navegador (como DeviceKey de la app). El servidor solo guarda su huella, y con ella
 * sabe qué pedidos son de esta persona: para ver cómo van, cancelarlos o borrarlos.
 */
function clientKey() {
  let key = readJson(KEYS.clientKey, null);
  if (typeof key === "string" && key.length >= 20) return key;
  const bytes = crypto.getRandomValues(new Uint8Array(32));
  key = btoa(String.fromCharCode(...bytes)).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
  writeJson(KEYS.clientKey, key);
  return key;
}

/** "612 345 678": se lee mejor y la voz lo dice como se dice en España. */
function formatPhone(phone) {
  let digits = digitsOf(phone);
  if (!digits) return phone || "";
  let prefix = "";
  if (phone.trim().startsWith("+") && digits.length > 9) {
    prefix = "+" + digits.slice(0, -9) + " ";
    digits = digits.slice(-9);
  }
  return prefix + digits.match(/.{1,3}/g).join(" ");
}

/** Identificador GoMad: 8 letras y números, sin 0/O ni 1/I/L para que no se confundan al dictarlo. */
const normalizeGoMadId = (s) => (s || "").replace(/[^a-z0-9]/gi, "").toUpperCase();
const isGoMadId = (id) => /^[2-9A-HJKMNP-Z]{8}$/.test(id || "");
/** En dos grupos, fácil de dictar: "7KQ4-X9PA". */
const formatGoMadId = (id) => (id ? `${id.slice(0, 4)}-${id.slice(4)}` : "");

const formatDate = (iso) =>
  new Date(iso).toLocaleString("es-ES", { day: "2-digit", month: "2-digit", year: "numeric", hour: "2-digit", minute: "2-digit" });

const telHref = (phone) => `tel:${(phone || "").replace(/[^\d+]/g, "")}`;

function el(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text != null) node.textContent = text;
  return node;
}

function button(text, className, onClick) {
  const b = el("button", className, text);
  b.type = "button";
  b.addEventListener("click", onClick);
  return b;
}

function callLink(text, phone, label) {
  const a = el("a", "btn btn-secondary", text);
  a.href = telHref(phone);
  if (label) a.setAttribute("aria-label", label);
  return a;
}

function vibrate() {
  try { navigator.vibrate?.(200); } catch { /* sin vibración */ }
}

/** fetch con tiempo límite. Devuelve la respuesta o null si no hay conexión. */
async function api(url, options = {}) {
  try {
    return await fetch(url, { cache: "no-store", signal: AbortSignal.timeout?.(20000), ...options });
  } catch {
    return null;
  }
}

// ───────────── Vistas ─────────────

let currentView = null;
let subViewInHistory = false; // true si hay una entrada en el historial del navegador para «volver».

/** La pantalla de inicio: hacer pedidos (si ya hay datos guardados) o el registro. */
const isHomeView = (name) => name === (loadProfile() ? "main" : "setup") && !(name === "setup" && isEditing);

function showView(name) {
  closeMenu();
  for (const section of document.querySelectorAll(".view")) section.hidden = section.id !== `view-${name}`;
  currentView = name;
  window.scrollTo(0, 0);
  document.querySelector(`#view-${name} h1`)?.focus({ preventScroll: true });
  if (name !== "volunteer") stopVolunteerAutoRefresh();
  if (name !== "main" && name !== "contacts") stopContactsPolling();
  if (name !== "main") speaker.stop();

  // Cualquier pantalla que no sea la de inicio añade una entrada al historial, para que también
  // el botón «atrás» del móvil vuelva al inicio en vez de salir de la página.
  if (!isHomeView(name) && !subViewInHistory) {
    history.pushState({ gomad: "sub" }, "");
    subViewInHistory = true;
  }
  updateMenu();
}

/** «← Volver»: siempre a la pantalla de inicio (la de hacer pedidos), que es la que la persona conoce. */
function goBack() {
  if (subViewInHistory) history.back(); // El evento popstate lleva al inicio.
  else goHome();
}

window.addEventListener("popstate", () => {
  subViewInHistory = false;
  if (dialog.open) dialog.close("cancel");
  goHome();
});

// ───────────── Menú desplegable ─────────────

const menuBtn = $("menu-btn");
const menu = $("menu");

function updateMenu() {
  // Con la persona registrada solo se ven sus opciones: «Soy voluntario» y «Soy contacto de emergencias»
  // solo aparecen antes de registrarse, para que nadie entre ahí por error.
  const registered = !!loadProfile();
  for (const item of menu.querySelectorAll("[data-when=registered]")) item.hidden = !registered;
  for (const item of menu.querySelectorAll("[data-when=guest]")) item.hidden = registered;
  $("voice-toggle").textContent = voiceEnabled() ? "🔈  Avisos por voz: Sí" : "🔇  Avisos por voz: No";
}

function openMenu() {
  updateMenu();
  menu.hidden = false;
  menuBtn.setAttribute("aria-expanded", "true");
  menu.querySelector(".menu-item:not([hidden])")?.focus();
}

function closeMenu() {
  if (menu.hidden) return;
  menu.hidden = true;
  menuBtn.setAttribute("aria-expanded", "false");
}

menuBtn.addEventListener("click", () => (menu.hidden ? openMenu() : closeMenu()));
document.addEventListener("click", (e) => {
  if (!menu.hidden && !e.target.closest(".menu-wrap")) closeMenu();
});
document.addEventListener("keydown", (e) => {
  if (e.key === "Escape" && !menu.hidden) {
    closeMenu();
    menuBtn.focus();
  }
});

// ───────────── Diálogo (confirmar / avisar / pedir código) ─────────────

const dialog = $("dialog");

/**
 * Muestra una ventana y devuelve true/false (o el texto escrito si se pide un dato).
 * Sin `cancel` es un simple aviso.
 */
function ask({ title, message = "", ok = "Entendido", cancel = null, input = null }) {
  $("dialog-title").textContent = title;
  $("dialog-message").textContent = message;
  $("dialog-ok").textContent = ok;
  $("dialog-cancel").textContent = cancel || "";
  $("dialog-cancel").hidden = !cancel;

  const field = $("dialog-input");
  $("dialog-input-wrap").hidden = !input;
  field.value = "";
  field.placeholder = input?.placeholder || "";
  field.maxLength = input?.maxLength || 64;

  return new Promise((resolve) => {
    dialog.addEventListener("close", () => {
      const accepted = dialog.returnValue === "ok";
      resolve(input ? (accepted ? field.value.trim() : null) : accepted);
    }, { once: true });
    dialog.returnValue = "";
    dialog.showModal();
    (input ? field : $("dialog-ok")).focus();
  });
}

/**
 * Ventana con varias opciones (como DisplayActionSheetAsync de la app). Devuelve el índice elegido o null.
 */
function choose({ title, message = "", options, cancel = "Volver" }) {
  const box = $("dialog-choices");
  box.replaceChildren(...options.map((text, i) => {
    const b = el("button", "btn btn-secondary", text);
    b.value = `choice-${i}`;
    return b;
  }));
  box.hidden = false;
  $("dialog-ok").hidden = true;
  const answer = ask({ title, message, cancel });
  box.querySelector("button")?.focus();
  return answer.then(() => {
    box.hidden = true;
    box.replaceChildren();
    $("dialog-ok").hidden = false;
    const m = /^choice-(\d+)$/.exec(dialog.returnValue);
    return m ? Number(m[1]) : null;
  });
}

// Enter en el campo del código = aceptar.
$("dialog-input").addEventListener("keydown", (e) => {
  if (e.key === "Enter") {
    e.preventDefault();
    dialog.close("ok");
  }
});

// ───────────── Avisos por voz (lectura de textos) ─────────────

const voiceEnabled = () => readJson(KEYS.voice, true) !== false;

/** Elige la voz en español más natural que tenga el dispositivo (las «Natural»/«Online» suenan mucho menos a robot). */
function bestSpanishVoice() {
  const voices = speechSynthesis.getVoices().filter((v) => v.lang?.toLowerCase().startsWith("es"));
  const score = (v) =>
    (/natural|neural|online/i.test(v.name) ? 4 : 0) +
    (/google/i.test(v.name) ? 3 : 0) +
    (v.lang.toLowerCase() === "es-es" ? 2 : 0) +
    (v.localService ? 0 : 1);
  return voices.sort((a, b) => score(b) - score(a))[0] || null;
}

const speaker = {
  /** `always`: leer aunque los avisos por voz estén apagados (botones «Escuchar»). */
  speak(text, { always = false } = {}) {
    if ((!always && !voiceEnabled()) || !("speechSynthesis" in window) || !text) return;
    speechSynthesis.cancel();
    const u = new SpeechSynthesisUtterance(text);
    u.lang = CONFIG.speechCulture;
    const voice = bestSpanishVoice();
    if (voice) u.voice = voice;
    u.rate = 0.95;
    speechSynthesis.speak(u);
  },
  stop() {
    if ("speechSynthesis" in window) speechSynthesis.cancel();
  },
};

// ───────────── Llamada de ayuda ─────────────

// Sin teléfono de ayuda configurado, el botón no se enseña (pregunta 8.1).
for (const b of document.querySelectorAll("[data-action=help]")) b.hidden = !CONFIG.helpPhoneNumber;

async function helpCall() {
  const call = await ask({
    title: "Llamar para pedir ayuda",
    message: `Vamos a llamar a una persona de GoMad (${CONFIG.helpPhoneNumber}). ¿Quieres llamar ahora?`,
    ok: "Sí, llamar",
    cancel: "No",
  });
  if (call) window.location.href = telHref(CONFIG.helpPhoneNumber);
}

// ═════════════ Registro / Mis datos ═════════════

let isEditing = false;

function openSetup(editing) {
  isEditing = editing;
  const p = loadProfile() || { name: "", phone: "", postalCode: "", street: "" };
  $("name").value = p.name;
  $("phone").value = p.phone;
  $("postal").value = p.postalCode;
  $("street").value = p.street;
  $("floor").value = p.floor || "";
  $("setup-title").textContent = editing ? "Mis datos" : "¡Bienvenido a GoMad!";
  $("setup-subtitle").textContent = editing
    ? "Cambia lo que quieras y pulsa «Guardar cambios»."
    : "Rellena tus datos una sola vez. Así los voluntarios sabrán dónde llevarte tu pedido.";
  $("setup-logo").hidden = editing;
  $("setup-back").hidden = !editing; // En el primer registro no hay a dónde volver.
  $("setup-save").textContent = editing ? "Guardar cambios" : "Guardar y continuar";
  $("privacy-row").hidden = editing;
  if (!editing) $("privacy").checked = false; // Después de «Borrar mis datos» hay que volver a aceptar.
  $("setup-delete").hidden = !editing;
  $("setup-error").hidden = true;
  showView("setup");
}

// «Borrar mis datos» (derecho de supresión, RGPD art. 17): borra a la persona del servidor (su identificador
// GoMad, sus contactos de emergencia y los pedidos ligados a él) y todo lo guardado en este navegador.
$("setup-delete").addEventListener("click", async () => {
  const sure = await ask({
    title: "¿Borrar todos tus datos?",
    message: "Se borrarán tu nombre, teléfono y dirección, tus pedidos y tus contactos de emergencia. "
      + "Los pedidos que aún no se hayan entregado se cancelarán. No se puede deshacer.",
    ok: "Sí, borrar todo",
    cancel: "No",
  });
  if (!sure) return;

  const failed = async () => ask({
    title: "No se ha podido borrar",
    message: "No hay conexión con GoMad. Inténtalo otra vez en un momento. Si sigue sin funcionar, "
      + "pide el borrado desde «Borrar mis datos», abajo del todo en la página.",
  });

  // 1. Los pedidos del historial de este navegador (también los hechos antes de tener identificador GoMad).
  // Con la clave de este navegador se borran todos sus pedidos del servidor, aunque ya no estén en el historial.
  const orderIds = readJson(KEYS.orders, []).map((o) => o.id).filter(Boolean);
  if (orderIds.length || readJson(KEYS.clientKey, null)) {
    const response = await api(`${CONFIG.ordersApi}/borrar`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-Client-Key": clientKey() },
      body: JSON.stringify({ ids: orderIds }),
    });
    if (!response?.ok) return failed();
  }

  // 2. Su identificador GoMad, sus contactos de emergencia y cualquier pedido ligado a él.
  const me = readJson(KEYS.beneficiary, null);
  if (me?.id && me?.token) {
    const response = await api(`${CONFIG.contactsApi}/beneficiarios/${encodeURIComponent(me.id)}`, {
      method: "DELETE",
      headers: { "X-Beneficiary-Token": me.token },
    });
    // 401 = el servidor ya no lo tenía: también vale.
    if (!response || (!response.ok && response.status !== 401)) return failed();
  }

  // 3. Todo lo guardado en este navegador.
  for (const key of Object.values(KEYS)) localStorage.removeItem(key);
  speaker.stop();
  await ask({ title: "Datos borrados", message: "Hemos borrado todos tus datos de GoMad." });
  updateMenu();
  openSetup(false);
});

function setupError(message, fieldId) {
  const box = $("setup-error");
  box.textContent = "⚠  " + message;
  box.hidden = false;
  if (fieldId) $(fieldId).focus();
}

$("setup-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const profile = {
    name: collapse($("name").value),
    phone: collapse($("phone").value),
    postalCode: $("postal").value.trim(),
    street: collapse($("street").value),
    floor: collapse($("floor").value),
  };

  const problem = validateProfile(profile);
  if (problem) return setupError(problem[1], problem[0]);
  if (!isEditing && !$("privacy").checked)
    return setupError("Marca la casilla para aceptar que guardemos tus datos. Sin ellos no podemos llevarte el pedido.", "privacy");

  // Los voluntarios están organizados por municipios: si nadie reparte en ese código postal, el pedido
  // no lo vería nadie. Sin conexión no se comprueba (se deja continuar).
  $("setup-save").disabled = true;
  const zone = await api(`zonas/${encodeURIComponent(profile.postalCode)}`);
  $("setup-save").disabled = false;
  if (zone?.ok) {
    const answer = await zone.json().catch(() => ({}));
    if (answer.servida === false)
      return setupError(answer.mensaje || "GoMad todavía no está disponible en tu municipio. Revisa que el código postal sea correcto.", "postal");
  }

  if (!writeJson(KEYS.profile, profile))
    return setupError("Este navegador no deja guardar datos (¿modo privado?). Prueba en una ventana normal.");

  openMain();
});

$("privacy").addEventListener("change", () => {
  if ($("privacy").checked && $("setup-error").textContent.includes("casilla")) $("setup-error").hidden = true;
});

// ═════════════ Principal ═════════════

const orderBox = $("order");
let isSending = false;
let isInterpreting = false; // Esperando a que el servidor interprete lo dictado.

function openMain() {
  const p = loadProfile();
  if (!p) return openSetup(false);
  $("main-title").textContent = p.name ? `¡Hola, ${p.name.split(" ")[0]}!` : "¡Hola!";
  $("delivery-address").textContent = `🏠  Te lo llevamos a: ${addressOf(p)} (CP ${p.postalCode})`;
  showView("main");
  setListeningUi(false);
  refreshOrders(); // Reenvía pendientes y mira cómo van los pedidos enviados.
  showOrdersInProgress();
  refreshContacts(); // Por si alguien ha pedido ser su contacto de emergencia.
  startContactsPolling();
}

function updateActionButtons() {
  const hasText = orderBox.value.trim().length > 0;
  const idle = !recognizer.listening && !isSending && !isInterpreting;
  $("send").disabled = !(hasText && idle);
  $("read-back").disabled = !(hasText && idle);
  $("clear").disabled = !(hasText && idle);
  $("mic").disabled = isSending || isInterpreting;
  orderBox.readOnly = !idle;
}

orderBox.addEventListener("input", updateActionButtons);

/** Junta el texto que ya había con el nuevo, separados por un punto. */
function combine(previous, addition) {
  previous = previous.trim();
  return previous ? `${previous.replace(/\.+$/, "")}. ${addition}` : addition;
}

// ───── Micrófono (reconocimiento de voz del navegador) ─────

const SpeechRecognition = window.SpeechRecognition || window.webkitSpeechRecognition;

const recognizer = {
  listening: false,
  engine: null,
  committed: "",   // Texto que ya había antes de empezar a hablar.
  finalText: "",
  interimText: "",
  silenceTimer: null,
  error: null,
};

function setListeningUi(listening) {
  recognizer.listening = listening;
  const mic = $("mic");
  document.querySelector(".mic-card").classList.toggle("listening", listening);
  mic.querySelector(".mic-icon").textContent = listening ? "⏹" : "🎤";
  $("mic-label").textContent = listening ? "Parar" : "Hablar";
  mic.setAttribute("aria-label", listening ? "Parar de escuchar" : "Hablar para hacer un pedido");
  $("live").hidden = !listening;

  if (listening) $("status").textContent = "Te escucho… habla ahora.\nCuando termines, toca «Parar».";
  else if (!orderBox.value.trim()) $("status").textContent = "Toca el botón verde y di qué necesitas.";
  else $("status").textContent = "Si quieres añadir algo más, toca «Hablar» otra vez.";

  updateActionButtons();
}

function resetSilenceTimer() {
  // Si la persona olvida pulsar «Parar», se para sola tras 4 segundos sin hablar.
  clearTimeout(recognizer.silenceTimer);
  recognizer.silenceTimer = setTimeout(() => recognizer.engine?.stop(), 4000);
}

const micDeniedMessage = {
  title: "Necesitamos el micrófono",
  message: "Para pedir hablando, permite el micrófono en el navegador (el icono del candado junto a la dirección). Mientras tanto, puedes escribir tu pedido.",
};

async function startListening() {
  speaker.stop(); // Que no se escuche a sí mismo.

  if (!SpeechRecognition) {
    await ask({
      title: "No se puede usar la voz",
      message: "Este navegador no reconoce la voz. Usa Chrome, Edge o Safari, o escribe tu pedido en el recuadro.",
    });
    orderBox.focus();
    return;
  }

  const engine = new SpeechRecognition();
  engine.lang = CONFIG.speechCulture;
  engine.continuous = true;
  engine.interimResults = true;

  recognizer.engine = engine;
  recognizer.committed = orderBox.value.trim();
  recognizer.finalText = "";
  recognizer.interimText = "";
  recognizer.error = null;
  $("live").textContent = "";

  engine.onresult = (event) => {
    let finalText = "", interim = "";
    for (const result of event.results) {
      if (result.isFinal) finalText += result[0].transcript + " ";
      else interim += result[0].transcript + " ";
    }
    recognizer.finalText = finalText.trim();
    recognizer.interimText = interim.trim();
    const all = `${recognizer.finalText} ${recognizer.interimText}`.trim();
    $("live").textContent = all ? `«${all}…»` : "";
    resetSilenceTimer();
  };

  engine.onerror = (event) => {
    recognizer.error = event.error;
  };

  engine.onend = async () => {
    clearTimeout(recognizer.silenceTimer);
    recognizer.engine = null;
    if (!recognizer.listening) return;

    const heard = `${recognizer.finalText} ${recognizer.interimText}`.trim();
    const error = recognizer.error;

    if (error === "not-allowed" || error === "service-not-allowed") {
      setListeningUi(false);
      await ask(micDeniedMessage);
      return;
    }
    if (error === "network" && !heard) {
      setListeningUi(false);
      await ask({
        title: "No se puede usar la voz",
        message: "Para reconocer la voz hace falta internet. Comprueba la conexión o escribe tu pedido.",
      });
      return;
    }
    finishListening(heard);
  };

  try {
    engine.start();
    setListeningUi(true);
    resetSilenceTimer();
    vibrate();
  } catch {
    recognizer.engine = null;
    setListeningUi(false);
    await ask({
      title: "No se puede usar la voz",
      message: "Ahora mismo no se puede reconocer la voz. Puedes escribir tu pedido o llamar para pedir ayuda.",
    });
  }
}

async function finishListening(heard) {
  setListeningUi(false);
  vibrate();

  heard = (heard || "").trim();
  if (!heard) {
    const notHeard = "No te he oído bien. Toca «Hablar» e inténtalo otra vez, un poco más cerca del micrófono.";
    $("status").textContent = notHeard;
    speaker.speak(notHeard);
    return;
  }

  heard = heard[0].toLocaleUpperCase("es-ES") + heard.slice(1);

  // El servidor interpreta lo dicho: ¿es un pedido o ha pulsado sin querer? (ver GoMad.Server/Ia).
  // Si no responde, se sigue como siempre: se añade lo oído y la persona lo revisa.
  isInterpreting = true;
  updateActionButtons();
  $("status").textContent = "Un momento, estoy entendiendo tu pedido…";
  const result = await interpretOrder(heard);
  isInterpreting = false;

  if (result?.tipo === "no_es_pedido") {
    orderBox.value = recognizer.committed;
    updateActionButtons();
    $("status").textContent = recognizer.committed
      ? "No he añadido nada. Tu pedido sigue como estaba."
      : "No se ha enviado nada. Cuando quieras pedir algo, toca «Hablar».";
    speaker.speak(result.respuesta || "Parece que no querías hacer un pedido. No se ha enviado nada.");
    return;
  }

  orderBox.value = combine(recognizer.committed, result?.textoCorregido?.trim() || heard);
  updateActionButtons();
  if (result?.excluidos?.length) {
    // Pedía algo que GoMad no puede llevar (tabaco, lotería, butano, medicamentos con receta…): el servidor ya lo
    // ha quitado del texto y aquí se le explica.
    const warning = result.respuesta || "He quitado de tu pedido algo que no podemos llevar. Revísalo y toca «Enviar pedido».";
    $("status").textContent = "⚠ " + warning;
    speaker.speak(warning);
    return;
  }
  if (result?.tipo === "dudoso") {
    $("status").textContent = "No estoy seguro de haberte entendido. Revisa el texto: si está bien, toca «Enviar pedido»; si no, «Borrar».";
    speaker.speak(result.respuesta || "No estoy seguro de haberte entendido. Revisa tu pedido.");
    return;
  }
  $("status").textContent = "¡Entendido! Revisa tu pedido y toca «Enviar pedido».";
  // Se lee en voz alta lo que se ha entendido, para que la persona sepa que es correcto sin tener que leerlo.
  // Si ya había texto antes, se lee el pedido completo.
  speaker.speak(result?.respuesta && !recognizer.committed
    ? result.respuesta
    : `He entendido: ${orderBox.value}. Si está bien, toca Enviar pedido.`);
}

/** Pregunta al servidor qué ha querido decir la persona. Null si no hay conexión o falla (se sigue sin IA). */
async function interpretOrder(text) {
  const res = await api(`${CONFIG.ordersApi}/interpretar`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ texto: text }),
  });
  if (!res?.ok) return null;
  try {
    return await res.json();
  } catch {
    return null;
  }
}

$("mic").addEventListener("click", () => {
  if (!recognizer.listening) startListening();
  else if (recognizer.engine) recognizer.engine.stop(); // El texto final llega en onend.
  else finishListening(`${recognizer.finalText} ${recognizer.interimText}`);
});

// ───── Botones del pedido ─────

$("read-back").addEventListener("click", () => {
  const text = orderBox.value.trim();
  // Aunque los avisos por voz estén apagados, este botón sí lee el pedido: es lo que se ha pedido.
  if (text) speaker.speak(`Tu pedido es: ${text}`, { always: true });
});

$("clear").addEventListener("click", async () => {
  const clear = await ask({
    title: "¿Borrar el pedido?",
    message: "Se borrará el texto y podrás empezar de nuevo.",
    ok: "Sí, borrar",
    cancel: "No",
  });
  if (!clear) return;
  speaker.stop();
  orderBox.value = "";
  setListeningUi(false);
  orderBox.focus();
});

$("send").addEventListener("click", async () => {
  const text = orderBox.value.trim();
  if (!text) return;
  speaker.stop();

  const p = loadProfile();
  const confirm = await ask({
    title: "¿Enviamos tu pedido?",
    message: `${text}\n\nTe lo llevaremos a:\n${addressOf(p)} (CP ${p.postalCode})`,
    ok: "Sí, enviar",
    cancel: "No, todavía no",
  });
  if (!confirm) return;

  setSending(true);
  let result;
  try {
    result = await sendOrder(createOrder(text, p));
  } finally {
    setSending(false);
  }

  if (result === "failed" || result === "invalid" || result === "too-many") {
    const failed =
      result === "too-many" ? "Se han enviado muchos pedidos seguidos. Espera un minuto y vuelve a intentarlo."
      : result === "invalid" ? (lastRejection || "Hay algún dato que no es correcto. Revisa «Mis datos» en el menú y vuelve a intentarlo.")
      : "No se ha podido enviar. Inténtalo otra vez en un momento.";
    speaker.speak(failed);
    await ask({ title: "No se ha podido enviar", message: failed });
    return;
  }

  let title, message;
  if (result === "queued") {
    title = "Pedido guardado";
    message = "Ahora mismo no hay internet. Tu pedido está guardado y se enviará solo en cuanto haya conexión (con esta página abierta). Puedes verlo en Menú → «Mis pedidos anteriores».";
  } else {
    title = "¡Pedido enviado!";
    // El servidor dice cuándo esperarlo según el horario de reparto (pregunta 4.5).
    // Si el pedido llevaba algo que no se puede llevar (tabaco, lotería…), el servidor lo ha quitado y lo dice.
    message = (lastCreated?.aviso ? lastCreated.aviso + " " : "")
      + (lastDeliveryMessage || "Un voluntario lo recogerá en cuanto pueda.")
      + ` Te lo llevará a ${addressOf(p)}.` + (p.phone ? ` Si necesita algo, te llamará al ${formatPhone(p.phone)}.` : "");
  }

  showOrdersInProgress();
  vibrate();
  speaker.speak(`${title}. ${message}`);
  await ask({ title, message, ok: "Vale" });
  speaker.stop();
  orderBox.value = "";
  setListeningUi(false);
});

function setSending(sending) {
  isSending = sending;
  $("send").textContent = sending ? "Enviando…" : "✔  Enviar pedido";
  $("send").setAttribute("aria-busy", String(sending));
  updateActionButtons();
}

// ───── Envío y cola de pendientes ─────

function uuid() {
  if (crypto.randomUUID) return crypto.randomUUID();
  const b = crypto.getRandomValues(new Uint8Array(16));
  b[6] = (b[6] & 0x0f) | 0x40;
  b[8] = (b[8] & 0x3f) | 0x80;
  const h = [...b].map((x) => x.toString(16).padStart(2, "0")).join("");
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`;
}

function createOrder(text, p) {
  return {
    id: uuid(),
    createdAt: new Date().toISOString(),
    text,
    name: p.name,
    phone: p.phone,
    postalCode: p.postalCode,
    street: p.street,
    floor: p.floor || null,
    beneficiaryId: isGoMadId(readJson(KEYS.beneficiary, null)?.id) ? readJson(KEYS.beneficiary, null).id : null,
    status: null,        // "pendiente" | "aceptado" | "entregado" | "cancelado", según el servidor.
    volunteerName: null, // Quién lo lleva.
    rejectedReason: null,
    sentToServer: false,
    pending: false,
    delivered: false,
  };
}

let lastRejection = null;
let lastDeliveryMessage = null;
let lastCreated = null; // Respuesta del servidor: { texto, aviso } (lo que haya quitado, como el tabaco).

/** "sent" | "offline" | "invalid" | "too-many" */
async function postOrder(order) {
  const body = JSON.stringify({
    id: order.id, createdAt: order.createdAt, text: order.text, name: order.name,
    phone: order.phone, postalCode: order.postalCode, street: order.street,
    floor: order.floor || null,
    beneficiaryId: order.beneficiaryId || null,
    clientKey: clientKey(),
  });
  lastRejection = null;
  lastCreated = null;
  const response = await api(CONFIG.ordersApi, { method: "POST", headers: { "Content-Type": "application/json" }, body });
  if (!response) return "offline";
  if (response.ok) {
    const created = await response.json().catch(() => ({}));
    lastDeliveryMessage = created.mensajeEntrega || null;
    lastCreated = created;
    return "sent";
  }
  if (response.status === 400) return "invalid";
  if (response.status === 422) {
    // Zona no servida o producto excluido (tabaco, lotería, receta…): el servidor explica el motivo.
    lastRejection = (await response.json().catch(() => ({}))).mensaje || null;
    return "invalid";
  }
  if (response.status === 429) return "too-many";
  return "offline"; // Servidor caído o túnel cerrado: se reintentará.
}

async function sendOrder(order) {
  const result = await postOrder(order);
  const orders = loadOrders();
  if (result === "sent") {
    // Se guarda tal y como lo verá el voluntario (sin lo que se haya quitado).
    orders.unshift({ ...order, text: lastCreated?.texto || order.text, sentToServer: true, status: "pendiente" });
    saveOrders(orders); // Si falla la copia local no es un error: el pedido ya está en el servidor.
    return "sent";
  }
  if (result === "offline") {
    orders.unshift({ ...order, pending: true });
    return saveOrders(orders) ? "queued" : "failed";
  }
  return result;
}

let retrying = false;

/**
 * Reenvía los pedidos que se quedaron sin enviar (como RetryPendingAsync de la app).
 * Devuelve { sent, rejection }: cuántos se han enviado y, si alguno se ha rechazado, por qué.
 */
async function sendPendingOrders() {
  if (retrying) return { sent: 0, rejection: null };
  retrying = true;
  try {
    const pending = loadOrders().filter((o) => o.pending);
    const sent = new Map(); // id → texto final
    const rejected = new Map();
    for (const order of pending) {
      const result = await postOrder(order);
      if (result === "offline" || result === "too-many") break; // Seguramente sigue sin conexión.
      if (result === "sent") sent.set(order.id, lastCreated?.texto || null);
      else rejected.set(order.id, lastRejection || "hay algún dato que no es correcto"); // No se reintenta para siempre.
    }
    if (sent.size || rejected.size) {
      saveOrders(loadOrders().map((o) =>
        sent.has(o.id) ? { ...o, text: sent.get(o.id) || o.text, pending: false, sentToServer: true, status: "pendiente" }
        : rejected.has(o.id) ? { ...o, pending: false, rejectedReason: rejected.get(o.id) }
        : o));
    }
    return { sent: sent.size, rejection: rejected.size ? [...rejected.values()][0] : null };
  } finally {
    retrying = false;
  }
}

/** Pregunta al servidor cómo van los pedidos enviados. Devuelve los cambios: [{ before, after }]. */
async function refreshStatuses() {
  const open = loadOrders().filter((o) => o.sentToServer && !o.delivered && o.status !== "cancelado").slice(0, 50);
  if (!open.length) return [];
  const response = await api(`${CONFIG.ordersApi}/estado`, {
    method: "POST",
    headers: { "Content-Type": "application/json", "X-Client-Key": clientKey() },
    body: JSON.stringify({ ids: open.map((o) => o.id) }),
  });
  if (!response?.ok) return [];
  const views = new Map((await response.json().catch(() => [])).map((v) => [v.id, v]));

  const changes = [];
  const updated = loadOrders().map((o) => {
    const v = views.get(o.id);
    if (!v) return o;
    const after = { ...o, status: v.estado, volunteerName: v.voluntario || null, delivered: v.estado === "entregado" };
    if (after.status !== o.status || after.volunteerName !== o.volunteerName) changes.push({ before: o, after });
    return after;
  });
  if (changes.length) saveOrders(updated);
  return changes;
}

/** Qué decirle a la persona cuando cambia el estado de un pedido (como DescribeChange de la app). */
function describeChange({ after }) {
  switch (after.status) {
    case "aceptado": return `${after.volunteerName || "Un voluntario"} va a llevarte tu pedido.`;
    case "entregado": return "Tu pedido ya está entregado.";
    case "cancelado": return "Tu pedido se ha cancelado porque no ha podido llevarlo ningún voluntario. Puedes volver a pedirlo.";
    default: return null;
  }
}

/** Reenvía pendientes, mira cómo van los pedidos y avisa por escrito y en voz alta de lo que haya cambiado. */
async function refreshOrders() {
  const retry = await sendPendingOrders();
  const changes = await refreshStatuses();
  showOrdersInProgress();
  if (currentView === "orders") renderMyOrders();
  if (currentView !== "main" || recognizer.listening || isSending) return;

  const messages = [];
  if (retry.sent)
    messages.push(retry.sent === 1
      ? "Tu pedido pendiente ya se ha enviado a los voluntarios."
      : `Tus ${retry.sent} pedidos pendientes ya se han enviado a los voluntarios.`);
  if (retry.rejection) messages.push(`Un pedido que estaba guardado no se ha podido enviar: ${retry.rejection}`);
  messages.push(...changes.map(describeChange).filter(Boolean));
  if (!messages.length) return;

  const text = messages.join(" ");
  $("status").textContent = "🔔 " + text;
  speaker.speak(text);
  vibrate();
}

/** Recuadro de la pantalla principal con los pedidos que están en marcha. */
function showOrdersInProgress() {
  const inProgress = loadOrders().filter((o) => o.sentToServer && (o.status === "pendiente" || o.status === "aceptado"));
  $("main-orders").hidden = inProgress.length === 0;
  $("main-orders-text").textContent = inProgress.length === 1
    ? `Tu pedido: ${statusText(inProgress[0])}`
    : "Tus pedidos:\n" + inProgress.map((o) => `• ${statusText(o)}`).join("\n");
}

// Mientras la pantalla principal está abierta, cada 2 minutos se mira cómo van los pedidos.
setInterval(() => {
  if (document.visibilityState === "visible" && !dialog.open && (currentView === "main" || currentView === "orders")) refreshOrders();
}, 120000);

window.addEventListener("online", refreshOrders);
document.addEventListener("visibilitychange", () => {
  if (document.visibilityState === "visible") {
    refreshOrders();
    if (currentView === "main" || currentView === "contacts") refreshContacts();
  }
});

// ═════════════ Mis pedidos ═════════════

/** Como StatusDisplay de la app. */
function statusText(o) {
  if (o.rejectedReason) return `✖ No se ha enviado: ${o.rejectedReason}`;
  if (o.status === "cancelado") return "✖ Cancelado";
  if (o.delivered || o.status === "entregado") return "✔ Entregado";
  if (o.status === "aceptado") return `🙋 ${o.volunteerName || "Un voluntario"} te lo lleva`;
  if (o.sentToServer) return "📨 Enviado. Esperando a que un voluntario lo coja";
  if (o.pending) return "⏳ Se enviará solo en cuanto haya internet";
  return "📱 Guardado en este navegador";
}

/** Se puede cancelar mientras ningún voluntario lo haya aceptado (pregunta 4.7). Sin enviar, se quita sin más. */
const canCancel = (o) => !o.rejectedReason && !o.delivered
  && (o.pending || (o.sentToServer && (o.status === "pendiente" || o.status == null)));

async function cancelOrder(o) {
  const sure = await ask({ title: "¿Cancelar el pedido?", message: `${o.text}\n\nNo se te cobrará nada.`, ok: "Sí, cancelar", cancel: "No" });
  if (!sure) return;

  if (o.pending) {
    // Todavía no había llegado al servidor: basta con no enviarlo.
    saveOrders(loadOrders().map((x) => (x.id === o.id ? { ...x, pending: false, status: "cancelado" } : x)));
    speaker.speak("Pedido cancelado.");
    return renderMyOrders();
  }

  const response = await api(`${CONFIG.ordersApi}/${encodeURIComponent(o.id)}/cancelar`, {
    method: "POST",
    headers: { "X-Client-Key": clientKey() },
  });
  if (response?.ok) {
    saveOrders(loadOrders().map((x) => (x.id === o.id ? { ...x, status: "cancelado" } : x)));
    speaker.speak("Pedido cancelado.");
  } else if (response?.status === 409) {
    const { mensaje } = await response.json().catch(() => ({}));
    await ask({
      title: "Ya no se puede cancelar",
      message: mensaje || "Un voluntario ya se está encargando de tu pedido. Si necesitas cambiar algo, díselo cuando te llame.",
    });
    await refreshStatuses();
  } else if (response?.status === 404 || response?.status === 403) {
    await ask({ title: "No se ha podido cancelar", message: "Este pedido ya no está en GoMad." });
  } else {
    await ask({ title: "No se ha podido cancelar", message: "No hay conexión con GoMad. Inténtalo otra vez en un momento." });
  }
  renderMyOrders();
  showOrdersInProgress();
}

function renderMyOrders() {
  const list = $("orders-list");
  list.replaceChildren();
  const orders = loadOrders();
  $("orders-empty").hidden = orders.length > 0;

  for (const o of orders) {
    const li = el("li", "card");
    li.append(
      el("p", "caption", `🕒 ${formatDate(o.createdAt)}`),
      el("p", "order-text", o.text),
      el("p", "caption strong", statusText(o)),
      ...(canCancel(o) ? [button("✖  Cancelar este pedido", "btn btn-danger-outline", () => cancelOrder(o))] : []),
      button("🔁  Pedir lo mismo otra vez", "btn btn-secondary", () => {
        openMain();
        orderBox.value = combine(orderBox.value, o.text);
        updateActionButtons();
        $("status").textContent = "Revisa tu pedido y toca «Enviar pedido».";
        orderBox.focus();
      }),
    );
    list.append(li);
  }
}

// ═════════════ Contactos de emergencia: la persona que pide ═════════════

/** Devuelve { id, token } de esta persona, dándola de alta en el servidor si hace falta (null sin conexión). */
async function ensureBeneficiary() {
  const saved = readJson(KEYS.beneficiary, null);
  if (isGoMadId(saved?.id) && saved?.token) return saved; // Los antiguos de 10 cifras se cambian por uno nuevo.

  const response = await api(`${CONFIG.contactsApi}/beneficiarios`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ name: loadProfile()?.name || "" }),
  });
  if (!response?.ok) return null;
  const created = await response.json();
  writeJson(KEYS.beneficiary, { id: created.id, token: created.token });
  return created;
}

/** Contactos (pendientes y aceptados) o null si no hay conexión. */
async function fetchMyContacts() {
  let me = await ensureBeneficiary();
  if (!me) return null;
  let response = await api(`${CONFIG.contactsApi}/beneficiarios/${me.id}`, { headers: { "X-Beneficiary-Token": me.token } });
  if (response?.status === 401) {
    // El servidor ya no conoce este número (se borraron sus datos): se crea uno nuevo.
    localStorage.removeItem(KEYS.beneficiary);
    me = await ensureBeneficiary();
    if (!me) return null;
    response = await api(`${CONFIG.contactsApi}/beneficiarios/${me.id}`, { headers: { "X-Beneficiary-Token": me.token } });
  }
  if (!response?.ok) return null;
  return response.json();
}

let contactsTimer = null;

function startContactsPolling() {
  stopContactsPolling();
  contactsTimer = setInterval(() => {
    if (document.visibilityState === "visible" && !dialog.open) refreshContacts();
  }, 60000);
}

function stopContactsPolling() {
  clearInterval(contactsTimer);
  contactsTimer = null;
}

async function refreshContacts() {
  if (!loadProfile()) return;
  const contacts = await fetchMyContacts();
  const me = readJson(KEYS.beneficiary, null);
  if (currentView === "contacts") renderContactsView(contacts, me);
  if (currentView === "main") renderMainRequests(contacts);
}

function openContacts() {
  showView("contacts");
  $("contacts-status").textContent = "Cargando…";
  refreshContacts();
  startContactsPolling();
}

function requestCard(contact, { withActions }) {
  const li = el("li", "card");
  li.append(el("h2", null, `👤 ${contact.name}`), el("p", "caption", `📞 ${formatPhone(contact.phone)}`));
  if (withActions) {
    const row = el("div", "row");
    row.append(
      button("✅  Aceptar", "btn btn-primary", () => decide(contact, true)),
      button("❌  Rechazar", "btn btn-secondary", () => decide(contact, false)),
    );
    li.append(row);
  }
  return li;
}

function renderMainRequests(contacts) {
  const pending = (contacts || []).filter((c) => c.status === "pendiente");
  $("main-requests").hidden = pending.length === 0;
  $("main-requests-list").replaceChildren(...pending.map((c) => requestCard(c, { withActions: true })));
}

function renderContactsView(contacts, me) {
  $("my-id").textContent = me?.id ? formatGoMadId(me.id) : "Sin conexión";
  if (!contacts) {
    $("contacts-status").textContent = "⚠ Sin conexión con GoMad. Inténtalo otra vez en un momento.";
    return;
  }
  $("contacts-status").textContent = "";

  const pending = contacts.filter((c) => c.status === "pendiente");
  const accepted = contacts.filter((c) => c.status === "aceptado");

  $("contacts-pending-wrap").hidden = pending.length === 0;
  $("contacts-pending").replaceChildren(...pending.map((c) => requestCard(c, { withActions: true })));

  $("contacts-empty").hidden = accepted.length > 0;
  $("contacts-accepted").replaceChildren(...accepted.map((c) => {
    const li = requestCard(c, { withActions: false });
    const row = el("div", "row");
    row.append(
      callLink("📞  Llamar", c.phone, `Llamar a ${c.name}`),
      button("Quitar", "btn btn-secondary", () => decide(c, false, true)),
    );
    li.append(row);
    return li;
  }));
}

async function decide(contact, accept, removing = false) {
  const confirm = await ask(
    accept
      ? { title: "¿Aceptar contacto?", message: `${contact.name} (${formatPhone(contact.phone)}) será tu contacto de emergencia. Los voluntarios verán su teléfono cuando te lleven un pedido.`, ok: "Sí, aceptar", cancel: "No" }
      : removing
        ? { title: "¿Quitar contacto?", message: `${contact.name} dejará de ser tu contacto de emergencia.`, ok: "Sí, quitar", cancel: "No" }
        : { title: "¿Rechazar solicitud?", message: `${contact.name} no será tu contacto de emergencia.`, ok: "Sí, rechazar", cancel: "No" },
  );
  if (!confirm) return;

  const me = readJson(KEYS.beneficiary, null);
  const response = me && await api(`${CONFIG.contactsApi}/beneficiarios/${me.id}/solicitudes/${contact.id}`, {
    method: "PATCH",
    headers: { "Content-Type": "application/json", "X-Beneficiary-Token": me.token },
    body: JSON.stringify({ accept }),
  });
  if (!response?.ok) {
    await ask({ title: "No se ha podido guardar", message: "No hay conexión con GoMad. Inténtalo otra vez en un momento." });
    return;
  }
  if (accept) speaker.speak(`${contact.name} ya es tu contacto de emergencia.`);
  refreshContacts();
}

// ═════════════ Contactos de emergencia: el familiar / vecino ═════════════

const loadHelperRequests = () => readJson(KEYS.helperRequests, []);

function openHelper() {
  $("helper-error").hidden = true;
  showView("helper");
  refreshHelperRequests();
}

function helperError(message, fieldId) {
  $("helper-error").textContent = "⚠  " + message;
  $("helper-error").hidden = false;
  if (fieldId) $(fieldId).focus();
}

$("helper-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const name = collapse($("helper-name").value);
  const phone = collapse($("helper-phone").value);
  const beneficiaryId = normalizeGoMadId($("helper-id").value);

  if (name.length < 2) return helperError("Escribe tu nombre.", "helper-name");
  if (digitsOf(phone).length < 9) return helperError("Escribe tu teléfono (al menos 9 números).", "helper-phone");
  if (!isGoMadId(beneficiaryId))
    return helperError("El identificador GoMad tiene 8 letras y números (por ejemplo 7KQ4-X9PA). Revisa que esté bien escrito.", "helper-id");
  if (beneficiaryId === readJson(KEYS.beneficiary, null)?.id)
    return helperError("Ese es tu propio identificador GoMad. Escribe el de la persona a la que quieres ayudar.", "helper-id");

  $("helper-send").disabled = true;
  const response = await api(`${CONFIG.contactsApi}/solicitudes`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ beneficiaryId, name, phone }),
  });
  $("helper-send").disabled = false;

  if (!response) return helperError("No hay conexión con GoMad. Inténtalo otra vez en un momento.");
  if (response.status === 404) return helperError("No hay nadie con ese identificador GoMad. Revisa que esté bien escrito.", "helper-id");
  if (response.status === 429) return helperError("Se han enviado demasiadas solicitudes. Espera un rato y vuelve a intentarlo.");
  if (!response.ok) return helperError("Revisa los datos y vuelve a intentarlo.");

  const created = await response.json();
  const list = loadHelperRequests();
  list.unshift({ id: created.id, token: created.token, beneficiaryId, createdAt: new Date().toISOString(), status: "pendiente" });
  writeJson(KEYS.helperRequests, list);
  $("helper-id").value = "";
  $("helper-error").hidden = true;

  await ask({
    title: "Solicitud enviada",
    message: "La persona verá tu solicitud en su pantalla. Cuando la acepte, lo verás aquí abajo en «Tus solicitudes».",
  });
  refreshHelperRequests();
});

async function refreshHelperRequests() {
  const list = loadHelperRequests();
  $("helper-requests-wrap").hidden = list.length === 0;
  if (!list.length) return;

  const updated = await Promise.all(list.map(async (r) => {
    const response = await api(`${CONFIG.contactsApi}/solicitudes/${r.id}`, { headers: { "X-Contact-Token": r.token } });
    if (response?.ok) {
      const s = await response.json();
      return { ...r, status: s.status, beneficiaryName: s.beneficiaryName || r.beneficiaryName };
    }
    if (response?.status === 404) return { ...r, status: "rechazado" };
    return r; // Sin conexión: se deja el último estado conocido.
  }));
  writeJson(KEYS.helperRequests, updated);

  $("helper-requests").replaceChildren(...updated.map((r) => {
    const li = el("li", "card");
    const status =
      r.status === "aceptado" ? ["✅ Aceptada" + (r.beneficiaryName ? ` por ${r.beneficiaryName}` : ""), "badge ok"]
      : r.status === "rechazado" ? ["❌ No aceptada", "badge no"]
      : ["⏳ Esperando a que la acepte", "badge"];
    li.append(
      el("p", null, `Identificador GoMad: ${formatGoMadId(r.beneficiaryId)}`),
      el("p", status[1], status[0]),
      el("p", "caption", `Enviada el ${formatDate(r.createdAt)}`),
    );
    return li;
  }));
}

// ═════════════ Voluntarios ═════════════
// Entran con el usuario y la contraseña que les da GoMad y el código de su municipio.
// Solo ven los pedidos de ese municipio. La sesión se recuerda en este navegador hasta «Cerrar sesión».

let volunteerSession = null; // { token, usuario, municipio, nombreMunicipio }
let volunteerTimer = null;

const loadVolunteerSession = () => readJson(KEYS.volunteerSession, null);
const authHeaders = () => ({ Authorization: `Bearer ${volunteerSession?.token || ""}` });

/** { status: "ok" | "unauthorized" | "offline", orders? } */
async function fetchPending() {
  const response = await api(CONFIG.ordersApi, { headers: authHeaders() });
  if (!response) return { status: "offline" };
  if (response.status === 401 || response.status === 403) return { status: "unauthorized" };
  if (!response.ok) return { status: "offline" };
  const orders = await response.json();
  return {
    status: "ok",
    // El servidor ya los ordena: primero los que lleva este voluntario y luego los que más llevan esperando.
    orders: orders.filter((o) => !o.delivered),
  };
}

/** «Soy voluntario»: si ya hay sesión abierta va directo a los pedidos; si no, al inicio de sesión. */
async function openVolunteer() {
  volunteerSession = loadVolunteerSession();
  if (!volunteerSession?.token) return openVolunteerLogin();

  const result = await fetchPending();
  if (result.status === "unauthorized") return openVolunteerLogin("Tu sesión ha caducado. Vuelve a entrar.");
  if (result.status === "offline") {
    await ask({ title: "Sin conexión", message: "No se puede conectar con GoMad. Comprueba que tienes internet e inténtalo otra vez." });
    return;
  }
  showVolunteerOrders(result.orders);
}

function openVolunteerLogin(message) {
  stopVolunteerAutoRefresh();
  volunteerSession = null;
  localStorage.removeItem(KEYS.volunteerSession);
  $("vol-password").value = "";
  $("vol-login-error").textContent = message ? "⚠  " + message : "";
  $("vol-login-error").hidden = !message;
  showView("volunteer-login");
}

function volunteerLoginError(message, fieldId) {
  $("vol-login-error").textContent = "⚠  " + message;
  $("vol-login-error").hidden = false;
  if (fieldId) $(fieldId).focus();
}

$("vol-login-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const usuario = $("vol-user").value.trim();
  const contrasena = $("vol-password").value;
  const municipio = $("vol-municipality").value.replace(/D/g, "");

  if (!usuario) return volunteerLoginError("Escribe tu usuario.", "vol-user");
  if (!contrasena) return volunteerLoginError("Escribe tu contraseña.", "vol-password");
  if (municipio.length !== 5) return volunteerLoginError("El código de municipio tiene 5 números.", "vol-municipality");

  $("vol-login-send").disabled = true;
  const response = await api("voluntarios/sesion", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ usuario, contrasena, municipio }),
  });
  $("vol-login-send").disabled = false;

  if (!response) return volunteerLoginError("No hay conexión con GoMad. Inténtalo otra vez en un momento.");
  if (response.status === 429) return volunteerLoginError("Demasiados intentos. Espera un minuto y vuelve a probar.");
  if (response.status === 401) {
    const { error } = await response.json().catch(() => ({}));
    return error === "municipio"
      ? volunteerLoginError("Ese código de municipio no existe o no es de tu cuenta.", "vol-municipality")
      : volunteerLoginError("El usuario o la contraseña no son correctos.", "vol-password");
  }
  if (!response.ok) return volunteerLoginError("No se ha podido entrar. Inténtalo otra vez.");

  volunteerSession = await response.json();
  writeJson(KEYS.volunteerSession, volunteerSession);
  $("vol-password").value = "";

  const result = await fetchPending();
  if (result.status !== "ok") return volunteerLoginError("No se han podido cargar los pedidos. Inténtalo otra vez.");
  showVolunteerOrders(result.orders);
});

function showVolunteerOrders(orders) {
  $("vol-title").textContent = volunteerSession.nombre ? `¡Hola, ${volunteerSession.nombre}!` : "¡Bienvenido, voluntario!";
  $("vol-who").textContent = `📍 ${volunteerSession.nombreMunicipio} (${volunteerSession.municipio}) · ${volunteerSession.usuario}`;
  showView("volunteer");
  renderVolunteerOrders(orders);
  loadVolunteerSummary();
  startVolunteerAutoRefresh();
}

/** Pedidos entregados y horas (para los certificados de voluntariado) y teléfono del coordinador. */
async function loadVolunteerSummary() {
  const response = await api("voluntarios/resumen", { headers: authHeaders() });
  if (!response?.ok) return;
  const s = await response.json().catch(() => null);
  if (!s) return;
  if (s.telefonoCoordinador) volunteerSession.telefonoCoordinador = s.telefonoCoordinador;
  const box = $("vol-summary");
  box.hidden = false;
  box.textContent = s.entregados === 0
    ? "Todavía no has entregado ningún pedido."
    : `Has entregado ${s.entregados} ${s.entregados === 1 ? "pedido" : "pedidos"} · `
      + (s.horas < 0.5 ? "menos de media hora de voluntariado." : `unas ${String(s.horas).replace(".", ",")} horas de voluntariado.`);
}

async function refreshVolunteer() {
  if (!volunteerSession) return;
  const result = await fetchPending();
  if (result.status === "unauthorized") return sessionExpired();
  if (result.status === "offline") {
    $("vol-source").textContent = "⚠ Sin conexión con GoMad. Toca «Actualizar» para reintentar.";
    return; // Se deja la lista que hubiera.
  }
  renderVolunteerOrders(result.orders);
  loadVolunteerSummary();
}

function startVolunteerAutoRefresh() {
  stopVolunteerAutoRefresh();
  volunteerTimer = setInterval(() => {
    if (document.visibilityState === "visible" && !dialog.open) refreshVolunteer();
  }, 60000);
}

function stopVolunteerAutoRefresh() {
  clearInterval(volunteerTimer);
  volunteerTimer = null;
}

const mapsAddress = (o) => `${o.street}, ${o.postalCode}, ${CONFIG.deliveryCountry}`;

// ───── Ruta para entregar todos los pedidos ─────

/** Google Maps acepta como mucho 9 paradas intermedias + el destino en un enlace. */
const MAX_ROUTE_STOPS = 10;

/**
 * Ordena las paradas para no ir y volver: primero por código postal y luego por calle y número.
 * Google Maps no reordena las paradas del enlace, así que este orden es el que seguirá.
 */
function routeOrder(orders) {
  const key = (o) => {
    const street = o.street.toLocaleLowerCase("es-ES");
    const number = parseInt((street.match(/\d+/) || ["0"])[0], 10);
    return [o.postalCode, street.replace(/[\d,º°ª.\-\/]+.*$/, "").trim(), number];
  };
  return [...orders].sort((a, b) => {
    const [pa, sa, na] = key(a), [pb, sb, nb] = key(b);
    return pa.localeCompare(pb) || sa.localeCompare(sb, "es") || na - nb;
  });
}

function renderRoute(allOrders) {
  // Solo los que lleva este voluntario: de los demás no se ve la dirección hasta pulsar «Lo llevo yo».
  const orders = allOrders.filter((o) => o.mine && o.street);
  const box = $("vol-route");
  box.hidden = orders.length < 2;
  if (box.hidden) return;

  const stops = routeOrder(orders).slice(0, MAX_ROUTE_STOPS);
  const destination = stops[stops.length - 1];
  const waypoints = stops.slice(0, -1);
  // Sin «origin»: Google Maps sale desde donde esté el voluntario.
  const link = $("vol-route-link");
  link.href = "https://www.google.com/maps/dir/?api=1&travelmode=driving" +
    `&destination=${encodeURIComponent(mapsAddress(destination))}` +
    (waypoints.length ? `&waypoints=${waypoints.map((o) => encodeURIComponent(mapsAddress(o))).join("%7C")}` : "");
  link.textContent = `🗺  Ver ruta para entregar los ${stops.length} pedidos`;

  $("vol-route-stops").replaceChildren(...stops.map((o) =>
    el("li", null, `${o.street} (CP ${o.postalCode}) — ${o.name?.trim() || "Sin nombre"}`)));
  $("vol-route-note").textContent = orders.length > MAX_ROUTE_STOPS
    ? `Google Maps admite ${MAX_ROUTE_STOPS} paradas por ruta: estos son los ${MAX_ROUTE_STOPS} primeros. Cuando los entregues, pulsa «Actualizar» para ver la ruta con los siguientes.`
    : "La ruta sale desde donde estás y sigue este orden:";
}

function renderVolunteerOrders(orders) {
  const time = new Date().toLocaleTimeString("es-ES", { hour: "2-digit", minute: "2-digit" });
  const mine = orders.filter((o) => o.mine).length;
  $("vol-source").textContent = `Actualizado a las ${time}. Llevas ${mine} · Disponibles ${orders.length - mine}.`;
  $("vol-empty").hidden = orders.length > 0;
  currentVolunteerOrders = orders;
  renderRoute(orders);

  $("vol-list").replaceChildren(...orders.map((o) => {
    if (!o.mine) return availableOrderCard(o);
    const name = o.name?.trim() || "Sin nombre";
    const address = `${o.street}${o.floor ? ", " + o.floor : ""} · CP ${o.postalCode}`;
    const li = el("li", "card");
    li.append(
      el("p", "badge", "🙋 Lo llevas tú"),
      el("h2", null, `👤 ${name}`),
      el("p", "order-text strong", o.text),
      el("p", "caption", `📍 ${address}`),
      ...(o.directions ? [el("p", "caption", `🧭 ${o.directions}`)] : []),
      el("p", "caption", `📞 ${formatPhone(o.phone)}`),
      el("p", "caption", `🕒 ${formatDate(o.createdAt)}`),
    );

    const row = el("div", "row");
    const map = el("a", "btn btn-secondary", "🗺  Cómo llegar");
    map.href = "https://www.google.com/maps/search/?api=1&query=" + encodeURIComponent(mapsAddress(o));
    map.target = "_blank";
    map.rel = "noopener noreferrer";
    row.append(map, callLink("📞  Llamar", o.phone, `Llamar a ${name}`));
    li.append(
      row,
      button("🔊  Escuchar pedido", "btn btn-secondary", () => speaker.speak(`Pedido de ${name}: ${o.text}`, { always: true })),
    );

    // Contactos de emergencia de esa persona (por si no contesta o no abre la puerta).
    for (const c of o.emergencyContacts || []) {
      const box = el("div", "notice card stack");
      box.append(
        el("p", "badge", `🆘 Contacto de emergencia: ${c.name}`),
        callLink(`📞  Llamar a ${c.name} (${formatPhone(c.phone)})`, c.phone),
      );
      li.append(box);
    }

    const done = button("✔  Entregado en mano", "btn btn-primary", () => markDelivered(o, name, address, li, done));
    li.append(
      done,
      button("⚠  Problema en la entrega", "btn btn-danger-outline", () => deliveryProblem(o, name)),
      button("↩  Ya no puedo llevarlo", "btn btn-secondary", () => volunteerAction(o, "soltar",
        "¿Dejas este pedido?", "Volverá a la lista para que lo lleve otro voluntario. Si ya has hablado con la persona, avísale.")),
    );
    return li;
  }));
}

/** Pedido que nadie ha cogido: solo la lista de la compra y la zona, hasta que alguien pulse «Lo llevo yo». */
function availableOrderCard(o) {
  const li = el("li", "card");
  li.append(
    el("p", "order-text strong", o.text),
    el("p", "caption", `📍 CP ${o.postalCode}`),
    el("p", "caption", `🕒 ${formatDate(o.createdAt)}${o.hoursWaiting >= 24 ? ` · ⚠ lleva ${o.hoursWaiting} horas esperando` : ""}`),
    ...(o.containsAlcohol ? [el("p", "caption", "🍷 Lleva alcohol: solo voluntarios mayores de edad")] : []),
    button("🙋  Lo llevo yo", "btn btn-primary", () => volunteerAction(o, "aceptar",
      "¿Llevas tú este pedido?", "Verás el nombre, el teléfono y la dirección de la persona, y ella verá tu nombre.")),
  );
  return li;
}

/** «Lo llevo yo» (aceptar) o «Ya no puedo llevarlo» (soltar). */
async function volunteerAction(order, action, title, message) {
  if (!(await ask({ title, message, ok: "Sí", cancel: "No" }))) return;
  const response = await api(`${CONFIG.ordersApi}/${encodeURIComponent(order.id)}/${action}`, {
    method: "POST",
    headers: authHeaders(),
  });
  if (response?.status === 401) return sessionExpired();
  if (response && !response.ok) {
    const { mensaje } = await response.json().catch(() => ({}));
    await ask({ title: "No se ha podido", message: mensaje || "Inténtalo otra vez en un momento." });
  } else if (!response) {
    await ask({ title: "Sin conexión", message: "No hay conexión con GoMad. Inténtalo otra vez en un momento." });
  }
  await refreshVolunteer();
}

let currentVolunteerOrders = [];

async function markDelivered(order, name, address, item, doneButton) {
  const confirm = await ask({
    title: "¿Pedido entregado?",
    message: `${name}\n${address}\n\n${order.text}\n\nRecuerda: la compra se entrega en mano, nunca se deja en la puerta.`,
    ok: "Sí, entregado en mano",
    cancel: "No",
  });
  if (!confirm) return;

  doneButton.disabled = true;
  const response = await api(`${CONFIG.ordersApi}/${encodeURIComponent(order.id)}`, {
    method: "PATCH",
    headers: { "Content-Type": "application/json", ...authHeaders() },
    body: JSON.stringify({ delivered: true }),
  });
  const status = response?.status ?? 0;

  if (status === 401 || status === 403) return sessionExpired();
  if ((status >= 200 && status < 300) || status === 404) {
    item.remove();
    currentVolunteerOrders = currentVolunteerOrders.filter((o) => o.id !== order.id);
    renderRoute(currentVolunteerOrders);
    $("vol-empty").hidden = currentVolunteerOrders.length > 0;
    $("vol-source").textContent = "✔ Pedido marcado como entregado.";
    loadVolunteerSummary();
    // Si el pedido se hizo desde este navegador, también se marca en «Mis pedidos».
    const mine = loadOrders();
    if (mine.some((o) => o.id === order.id))
      saveOrders(mine.map((o) => (o.id === order.id ? { ...o, delivered: true, status: "entregado" } : o)));
    return;
  }

  doneButton.disabled = false;
  await ask({ title: "No se ha podido guardar", message: "No hay conexión con GoMad. Inténtalo otra vez en un momento." });
}

// ───── Protocolo de entrega (pregunta 6.4), igual que en la app ─────
// 1. Emergencia clara (caída, inconsciente, muy desorientada): primero el 112.
// 2. No abre: llamarla. Si no contesta, llamar a su contacto de emergencia.
// 3. No se localiza a nadie: avisar al coordinador de voluntarios del ayuntamiento, que decide los siguientes pasos.
// La compra nunca se deja en la puerta sin entregarla en mano. Cada paso queda anotado en el pedido.
// ⚠ Protocolo PROVISIONAL: el definitivo lo acordarán el ayuntamiento y sus servicios sociales.

/** Anota una incidencia en el pedido. Devuelve "ok" | "unauthorized" | "offline". */
async function reportIncident(order, tipo, nota = null) {
  const response = await api(`${CONFIG.ordersApi}/${encodeURIComponent(order.id)}/incidencia`, {
    method: "POST",
    headers: { "Content-Type": "application/json", ...authHeaders() },
    body: JSON.stringify({ tipo, nota }),
  });
  if (response?.status === 401) return "unauthorized";
  return response?.ok ? "ok" : "offline";
}

const callPhone = (phone) => { window.location.href = telHref(phone); };

async function deliveryProblem(order, name) {
  const choice = await choose({
    title: "¿Qué ocurre?",
    options: ["🚑  Está caída, inconsciente o muy desorientada", "🚪  No abre la puerta", "📝  Otro problema"],
  });
  if (choice === 0) return emergency(order);
  if (choice === 1) return noAnswer(order, name);
  if (choice === 2) return otherProblem(order);
}

async function emergency(order) {
  reportIncident(order, "emergencia");
  const doCall = await ask({
    title: "Llama al 112 ahora",
    message: "Ante una emergencia, lo primero es llamar al 112 y seguir sus indicaciones. Quédate con la persona si puedes.",
    ok: "📞  Llamar al 112",
    cancel: "Ya he llamado",
  });
  if (doCall) callPhone("112");
  await ask({
    title: "Después del 112",
    message: "Cuando puedas, avisa a su contacto de emergencia y al coordinador de voluntarios. Toca otra vez «Problema en la entrega» → «No abre la puerta» si necesitas sus teléfonos.",
  });
}

async function noAnswer(order, name) {
  // Paso 1: llamarla.
  const step1 = await choose({ title: `Primero, llama a ${name}`, options: ["📞  Llamarla por teléfono", "Ya la he llamado y no contesta"] });
  if (step1 === 0 && order.phone) return callPhone(order.phone); // Si sigue sin abrir, volverá aquí.
  if (step1 !== 1) return;

  reportIncident(order, "no_abre");

  // Paso 2: sus contactos de emergencia.
  const contacts = order.emergencyContacts || [];
  if (contacts.length) {
    const options = [...contacts.map((c) => `📞  ${c.name} (${formatPhone(c.phone)})`), "No contesta nadie"];
    const step2 = await choose({ title: "Llama a su contacto de emergencia", options });
    if (step2 !== null && step2 < contacts.length) return callPhone(contacts[step2].phone);
    if (step2 !== contacts.length) return;
  } else {
    await ask({
      title: "No tiene contactos de emergencia",
      message: "Esta persona no tiene contactos de emergencia en GoMad. Pasa al siguiente paso: avisar al coordinador.",
    });
  }

  // Paso 3: el coordinador.
  reportIncident(order, "sin_localizar");
  await notifyCoordinator("No localizas a nadie. Avisa al coordinador de voluntarios del ayuntamiento: él decidirá los siguientes pasos.");
}

async function otherProblem(order) {
  const note = await ask({
    title: "Otro problema",
    message: "Cuéntanos qué ha pasado (por ejemplo, un trato inadecuado o una compra que no corresponde).",
    ok: "Enviar",
    cancel: "Volver",
    input: { placeholder: "Qué ha pasado", maxLength: 500 },
  });
  if (!note) return;
  const status = await reportIncident(order, "otra", note.slice(0, 500));
  if (status === "unauthorized") return sessionExpired();
  await notifyCoordinator(status === "ok"
    ? "Lo hemos anotado. Si es algo grave, avisa también al coordinador de voluntarios."
    : "No hay conexión y no se ha podido anotar. Avisa al coordinador de voluntarios.");
}

async function notifyCoordinator(message) {
  const text = message + "\n\nRecuerda: no dejes la compra en la puerta sin entregarla en mano.";
  const phone = volunteerSession?.telefonoCoordinador;
  if (!phone) return ask({ title: "Coordinador de voluntarios", message: text });
  if (await ask({ title: "Coordinador de voluntarios", message: text, ok: "📞  Llamar al coordinador", cancel: "Ahora no" }))
    callPhone(phone);
}

function sessionExpired() {
  openVolunteerLogin("Tu sesión ha caducado. Vuelve a entrar.");
}

async function volunteerLogout() {
  const session = loadVolunteerSession();
  if (session?.token) await api("voluntarios/sesion", { method: "DELETE", headers: { Authorization: `Bearer ${session.token}` } });
  localStorage.removeItem(KEYS.volunteerSession);
  volunteerSession = null;
  stopVolunteerAutoRefresh();
  goBack();
}

$("vol-refresh").addEventListener("click", refreshVolunteer);

// ═════════════ Navegación ═════════════

function goHome() {
  if (location.hash) history.replaceState(null, "", location.pathname);
  if (loadProfile()) openMain();
  else openSetup(false);
}

const actions = {
  home: goBack,
  back: goBack,
  help: helpCall,
  volunteer: () => {
    closeMenu();
    openVolunteer();
  },
  "volunteer-exit": volunteerLogout,
  payment: () => showView("payment"),
  helper: openHelper,
  "edit-data": () => openSetup(true),
  "my-contacts": openContacts,
  "my-orders": () => {
    closeMenu();
    renderMyOrders();
    showView("orders");
    refreshOrders(); // Al abrir, se mira cómo van.
  },
  "toggle-voice": () => {
    const on = !voiceEnabled();
    writeJson(KEYS.voice, on);
    if (!on) speaker.stop();
    updateMenu();
  },
};

document.addEventListener("click", (e) => {
  const target = e.target.closest("[data-action]");
  if (target) actions[target.dataset.action]?.();
});

// Accesos directos por dirección: …/#voluntarios y …/#contacto. Solo en dispositivos sin una persona
// registrada: en el suyo, GoMad siempre se abre en la pantalla de hacer pedidos.
function openFromHash() {
  if (loadProfile()) return null;
  if (location.hash === "#voluntarios" && currentView !== "volunteer" && currentView !== "volunteer-login")
    return openVolunteer().then(() => currentView || goHome());
  if (location.hash === "#contacto") return openHelper();
  return null;
}
window.addEventListener("hashchange", openFromHash);

// Algunos navegadores cargan las voces de lectura más tarde.
if ("speechSynthesis" in window) speechSynthesis.getVoices();

if (!openFromHash()) goHome();
