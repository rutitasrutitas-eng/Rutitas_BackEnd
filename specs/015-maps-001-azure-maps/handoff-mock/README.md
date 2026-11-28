# Rutitas MAPS-001 Mock - Contrato para integracion futura

CANDIDATO, no autorizacion de integrar/desplegar. Base API: /api/v1 (host autorizado aun no definido). Todas las operaciones requieren Authorization: Bearer <JWT de prueba valido>. No se incluye token. Solo Testing, deshabilitado por defecto. No usar datos reales ni mostrar rutas como navegacion.

| Metodo | Ruta | Parametros |
|---|---|---|
| GET | /maps/search | q requerido 2-160; limit 1-10 (5); countryCode 2 letras mayusculas (MX); latitude y longitude opcionales en pareja |
| GET | /maps/geocode | address requerido 3-200; countryCode opcional (MX) |
| GET | /maps/reverse-geocode | latitude y longitude requeridos |
| POST | /maps/directions | application/json; origin, destination, travelMode; waypoints opcional hasta 8; departAt opcional ISO 8601 o null |

Coordinate: latitude y longitude numericos, rangos [-90,90] y [-180,180]. GeoJSON usa [longitude, latitude]. Place: providerId, label, formattedAddress, position, countryCode, resultType; los campos opcionales admiten null segun YAML. Search: items (lista, vacia si no hay resultados). Geocode/Reverse: Place o 404. Directions: origin, destination, distanceMeters (int positivo), durationSeconds (int positivo), geometry, provider, calculatedAtUtc. Variante Mock: provider=mock, geometry LineString. El contrato candidato admite MultiLineString, aunque Mock solo genera LineString.

Ejemplos en examples.json son ilustrativos, construidos con los fixtures conocidos, no capturas HTTP. Fecha fija ilustrativa; en ejecucion es UTC del calculo. Distancia sintetica Haversine * 1.20, velocidad driving 40 km/h o walking 4.5 km/h. departAt no cambia el resultado Mock.

200 resultado; 400 entrada invalida; 401 JWT ausente/invalido; 403 defensa de autorizacion; 404 resultado ausente (excepto search); 429 limite (Retry-After); 502 error proveedor; 503 deshabilitado/indisponible; 504 timeout. Error application/problem+json; status/title y otros campos segun contrato, no depender de texto exacto.

Lookup: 10/min por usuario compartidos por tres GET; Directions 5/min; global local 100/min; timeout proveedor 8s; JSON hasta 16 KiB. Sin colas/reintentos. Cache-Control no-store. Los valores son configurables y candidatos; no son cuotas Azure. Android debe mostrar fallo cuando no haya resultado, no inventar distancias, no cachear ubicaciones ni incluir claves Azure.

No reemplazar el contrato oficial: esta variante cambia provider de azure-maps a mock y metadatos. DaRa/Ame deben confirmar conciliacion antes de integrar. No modificar Android ni AAB con este paquete. La revision de licencia MapLibre/Azure, identidad, cuota y autorizacion de llamada real siguen pendientes.
