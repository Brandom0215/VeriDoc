# Reglas de Código Optimizado y Sistema de Retroalimentación — VeriDoc

Guía práctica para mantener el código de **VeriDoc** limpio, organizado y con mensajes claros para el usuario final.

---

## 1. Organización de Carpetas

### Backend (`Veridoc.API`)
- `Feedback/FeedbackCodes.cs`: constantes únicas para códigos de error y aviso (cero textos repetidos).
- `Feedback/FeedbackMessages.cs`: catálogo de mensajes sencillos, categoría y sugerencia (`ActionHint`).
- `Feedback/ApiErrorFactory.cs`: fábrica única para crear y responder `ApiErrorResponseDto` reutilizando `JsonSerializerOptions`.
- `Feedback/DatabaseUnavailableException.cs`: excepción controlada para responder `HTTP 503` cuando la base de datos no está disponible.

### Frontend (`Veridoc.DemoClient`)
- `js/config.js`: límites de interfaz, esquemas de formulario, ejemplos y etiquetas amigables de campos.
- `js/feedback/catalog.js`: mensajes sencillos y discretos para el usuario final (sin jerga técnica).
- `js/feedback/resolver.js`: traduce errores de red, timeout, HTTP y códigos de la API a mensajes amigables.
- `js/feedback/toast.js`: avisos breves en esquina inferior (`aria-live="polite"`).
- `js/api/client.js`: peticiones `fetch` con `AbortController` (timeout) y detección de modo sin conexión.
- `js/ui/upload.js`: carga de archivos, vista previa local y filtros básicos (0 B, >10 MB, extensión y firma inicial).
- `js/ui/results.js`: diagnóstico, errores debajo de cada campo y detalles técnicos colapsables.
- `js/ui/views.js`: historial y catálogo de reglas con opción de reintento.
- `js/app.js`: orquestador de estado y eventos.

---

## 2. Reglas de Código Optimizado

1. **Una responsabilidad por archivo:** separar red (`api/`), textos (`feedback/`) e interfaz (`ui/`). Evitar archivos monolíticos.
2. **Retornos tempranos (*guard clauses*):** validar condiciones inválidas al inicio de la función para evitar `if/else` anidados.
3. **Cero strings mágicos:** usar `FeedbackCodes` en C# y `VeriDoc.feedbackCatalog` en JS.
4. **Cuidar memoria y rendimiento:**
   - En C#, reutilizar `JsonSerializerOptions` estático y liberar streams con `using`.
   - En JS, revocar siempre `URL.createObjectURL`, usar `DocumentFragment` para tablas y usar `AbortController` en cada `fetch`.
5. **Seguridad y privacidad (Ley 81 de 2019):**
   - Nunca incluir datos personales ni trazas internas en mensajes o logs.
   - Usar `textContent` en el DOM para prevenir XSS.
   - No duplicar reglas de negocio en el navegador; la decisión final pertenece al backend.

---

## 3. Reglas de Mensajes para el Usuario

1. **Sencillos y discretos:** redactar en español natural sin mostrar códigos HTTP, nombres internos de campos ni tecnicismos en la vista principal.
2. **Tres partes cuando hay error:** qué ocurrió, breve detalle y qué puede hacer el usuario (*Reintentar*, *Abrir configuración*, *Comprimir archivo*).
3. **Detalles técnicos aparte:** mantener el JSON completo y la referencia de trazabilidad únicamente dentro del desplegable *"Ver detalles técnicos"*.

---

## 4. Reglas de Comentarios Simples

- Comentar en **una sola línea breve en español** explicando la intención o el *por qué*, nunca lo obvio.
- En clases públicas de C# (por `GenerateDocumentationFile`), usar resúmenes cortos de una línea (`/// <summary>...</summary>`).
- Ejemplo correcto: `// Evita peticiones colgadas si el servidor tarda demasiado`
- Ejemplo a evitar: `// Crea un AbortController y ejecuta setTimeout`
