# دليل تكامل الموبايل: تحديد الإشعار كمقروء (Mark Notification as Read)

تم إضافة Endpoint جديدة لتحديد أي إشعار كمقروء للمستخدم الحالي.

---

## 1. رابط الـ API

```http
POST /api/v1/notifications/{id}/read
```

- **`{id}`**: الـ `id` (Guid) الخاص بالإشعار.
- **لا يوجد Request Body.**

---

## 2. الـ Headers المطلوبة

```http
Authorization: Bearer <JWT_TOKEN>
Accept: application/json
Accept-Language: ar   # أو en
```

---

## 3. الـ Response

### نجاح (`200 OK`)
```json
{
  "success": true,
  "errors": {},
  "data": true,
  "message": "تمت العملية بنجاح",
  "statusCode": 200
}
```

### حالات الخطأ المتوقعة

| Status Code | السبب |
|---|---|
| `401 Unauthorized` | المستخدم غير مسجل دخول أو الـ Token منتهي |
| `404 Not Found` | الإشعار غير موجود أو محذوف |
| `400 Bad Request` | الإشعار لا يخص المستخدم الحالي |

---

## 4. خطوات الربط في الموبايل

1. عند ضغط المستخدم على إشعار (في قائمة الإشعارات):
   - إذا كان `isRead == false`، استدعِ `POST /api/v1/notifications/{id}/read`.
2. عند نجاح الطلب (`200 OK`):
   - حدّث حالة الإشعار محلياً إلى `isRead = true`.
   - قلّل عداد الإشعارات غير المقروءة (أو أعد استدعاء `GET /api/v1/notifications/count`).
3. الـ Endpoint آمنة للتكرار (Idempotent): لو أُرسلت لإشعار مقروء بالفعل ترجع `200 OK` بدون خطأ.
