Команда CONNECT — нужна для входа пользователя.

Пример:
```json
{
  "version": 1,
  "type": "CONNECT",
  "requestId": "7979f1f5-0d85-4120-80f5-d9dd40e6b7a0",
  "payload": {
    "username": "vlad",
    "password": "<пароль>"
  }
}
```

Ответ CONNECT_ACK — нужен для подтверждения входа.

Пример:
```json
{
  "version": 1,
  "type": "CONNECT_ACK",
  "requestId": "7979f1f5-0d85-4120-80f5-d9dd40e6b7a0",
  "payload": {
    "userId": "8d2f70a8-1997-4cbf-9ba1-c15d55ca4d84",
    "username": "vlad",
    "connectedAt": "2026-11-24T18:00:00Z",
    "fileAccessToken": "<токен>"
  }
}
```

Команда CREATE_USER — нужна для создания учётной записи.

Пример:
```json
{
  "version": 1,
  "type": "CREATE_USER",
  "requestId": "7979f1f5-0d85-4120-80f5-d9dd40e6b7a0",
  "payload": {
    "username": "vlad",
    "password": "<пароль>"
  }
}
```

Ответ USER_CREATED — нужен для подтверждения создания учётной записи.

Пример:
```json
{
  "version": 1,
  "type": "USER_CREATED",
  "requestId": "7979f1f5-0d85-4120-80f5-d9dd40e6b7a0",
  "payload": {
    "username": "vlad"
  }
}
```

Команда DISCONNECT — нужна для отключения пользователя.

Пример:
```json
{
  "version": 1,
  "type": "DISCONNECT",
  "requestId": "7979f1f5-0d85-4120-80f5-d9dd40e6b7a0",
  "payload": {}
}
```

Команда PING — нужна для проверки активности соединения.

Пример:
```json
{
  "version": 1,
  "type": "PING",
  "requestId": "20f62083-e2ad-48be-bd74-acb9c01ac28a",
  "payload": {}
}
```

Ответ PONG — нужен для подтверждения активности соединения.

Пример:
```json
{
  "version": 1,
  "type": "PONG",
  "requestId": "20f62083-e2ad-48be-bd74-acb9c01ac28a",
  "payload": {
    "serverTime": "2026-11-24T18:00:00Z",
    "userReuestId": "20f62083-e2ad-48be-bd74-acb9c01ac28a"
  }
}
```

Команда SEND_MESSAGE — нужна для отправки личного текстового сообщения.

Пример:
```json
{
  "version": 1,
  "type": "SEND_MESSAGE",
  "requestId": "56b5258c-07a0-4e86-9dc8-00f3c749f2de",
  "payload": {
    "recipientId": "8d2f70a8-1997-4cbf-9ba1-c15d55ca4d84",
    "deliveryMode": "DIRECT",
    "contentType": "TEXT",
    "content": "Привет!"
  }
}
```

Ответ MESSAGE_SENT — нужен для подтверждения отправки сообщения.

Пример:
```json
{
  "version": 1,
  "type": "MESSAGE_SENT",
  "requestId": "56b5258c-07a0-4e86-9dc8-00f3c749f2de",
  "payload": {
    "messageId": "a0d16bb4-895a-4a4d-a48e-209e16f95e6b",
    "recipient": {
      "userId": "8d2f70a8-1997-4cbf-9ba1-c15d55ca4d84",
      "username": "alisa"
    },
    "sentAt": "2026-11-24T18:00:00Z"
  }
}
```

Событие NEW_MESSAGE — нужно для доставки личного сообщения получателю.

Пример:
```json
{
  "version": 1,
  "type": "NEW_MESSAGE",
  "requestId": null,
  "payload": {
    "messageId": "a0d16bb4-895a-4a4d-a48e-209e16f95e6b",
    "sender": {
      "userId": "4970d614-53fe-4da8-a9d1-87632410fcc0",
      "username": "vlad"
    },
    "deliveryMode": "DIRECT",
    "contentType": "TEXT",
    "content": "Привет!",
    "sentAt": "2026-11-24T18:00:00Z"
  }
}
```

Команда GET_ONLINE_USERS — нужна для получения списка подключённых пользователей.

Пример:
```json
{
  "version": 1,
  "type": "GET_ONLINE_USERS",
  "requestId": "25d126ef-f719-43ac-8d58-56c7257804c0",
  "payload": {
    "offset": 0,
    "fields": {
      "name": "alisa"
    }
  }
}
```

Ответ ONLINE_USERS_FOUND — нужен для передачи списка подключённых пользователей.

Пример:
```json
{
  "version": 1,
  "type": "ONLINE_USERS_FOUND",
  "requestId": "25d126ef-f719-43ac-8d58-56c7257804c0",
  "payload": {
    "users": [
      {
        "userId": "9506179c-356e-496e-b3e6-0897032a6d87",
        "username": "alisa"
      }
    ]
  }
}
```

Команда GET_HISTORY — нужна для получения истории личного или группового диалога.

Пример:
```json
{
  "version": 1,
  "type": "GET_HISTORY",
  "requestId": "25d126ef-f719-43ac-8d58-56c7257804c0",
  "payload": {
    "conversationType": "DIRECT",
    "peerUsername": "alisa",
    "offset": 0,
    "limit": 50
  }
}
```

Ответ MESSAGE_HISTORY — нужен для передачи истории диалога.

Пример:
```json
{
  "version": 1,
  "type": "MESSAGE_HISTORY",
  "requestId": "25d126ef-f719-43ac-8d58-56c7257804c0",
  "payload": {
    "conversationType": "DIRECT",
    "peerUsername": "alisa",
    "messages": [],
    "hasMore": false
  }
}
```

Команда CREATE_GROUP — нужна для создания группы.

Пример:
```json
{
  "version": 1,
  "type": "CREATE_GROUP",
  "requestId": "56b5258c-07a0-4e86-9dc8-00f3c749f2de",
  "payload": {
    "groupName": "Учебная группа",
    "isPrivate": false,
    "password": null
  }
}
```

Ответ GROUP_CREATED — нужен для подтверждения создания группы.

Пример:
```json
{
  "version": 1,
  "type": "GROUP_CREATED",
  "requestId": "56b5258c-07a0-4e86-9dc8-00f3c749f2de",
  "payload": {
    "groupId": "8d2f70a8-1997-4cbf-9ba1-c15d55ca4d84",
    "groupName": "Учебная группа",
    "isPrivate": false
  }
}
```

Команда FIND_GROUPS — нужна для поиска групп.

Пример:
```json
{
  "version": 1,
  "type": "FIND_GROUPS",
  "requestId": "56b5258c-07a0-4e86-9dc8-00f3c749f2de",
  "payload": {
    "name": "Учебная",
    "offset": 0
  }
}
```

Ответ GROUPS_FOUND — нужен для передачи найденных групп.

Пример:
```json
{
  "version": 1,
  "type": "GROUPS_FOUND",
  "requestId": "56b5258c-07a0-4e86-9dc8-00f3c749f2de",
  "payload": {
    "groups": [
      {
        "groupId": "8d2f70a8-1997-4cbf-9ba1-c15d55ca4d84",
        "groupName": "Учебная группа",
        "isPrivate": false
      }
    ]
  }
}
```

Команда JOIN_GROUP — нужна для вступления в группу.

Пример:
```json
{
  "version": 1,
  "type": "JOIN_GROUP",
  "requestId": "56b5258c-07a0-4e86-9dc8-00f3c749f2de",
  "payload": {
    "groupId": "8d2f70a8-1997-4cbf-9ba1-c15d55ca4d84",
    "password": null
  }
}
```

Ответ GROUP_JOINED — нужен для подтверждения вступления в группу.

Пример:
```json
{
  "version": 1,
  "type": "GROUP_JOINED",
  "requestId": "56b5258c-07a0-4e86-9dc8-00f3c749f2de",
  "payload": {
    "groupId": "8d2f70a8-1997-4cbf-9ba1-c15d55ca4d84"
  }
}
```

Команда LEAVE_GROUP — нужна для выхода из группы.

Пример:
```json
{
  "version": 1,
  "type": "LEAVE_GROUP",
  "requestId": "56b5258c-07a0-4e86-9dc8-00f3c749f2de",
  "payload": {
    "groupId": "8d2f70a8-1997-4cbf-9ba1-c15d55ca4d84"
  }
}
```

Ответ GROUP_LEFT — нужен для подтверждения выхода из группы.

Пример:
```json
{
  "version": 1,
  "type": "GROUP_LEFT",
  "requestId": "56b5258c-07a0-4e86-9dc8-00f3c749f2de",
  "payload": {
    "groupId": "8d2f70a8-1997-4cbf-9ba1-c15d55ca4d84"
  }
}
```

Команда SEND_GROUP_MESSAGE — нужна для отправки текстового сообщения участникам группы.

Пример:
```json
{
  "version": 1,
  "type": "SEND_GROUP_MESSAGE",
  "requestId": "56b5258c-07a0-4e86-9dc8-00f3c749f2de",
  "payload": {
    "groupId": "8d2f70a8-1997-4cbf-9ba1-c15d55ca4d84",
    "content": "Всем привет!"
  }
}
```

Событие GROUP_MESSAGE — нужно для доставки сообщения участникам группы.

Пример:
```json
{
  "version": 1,
  "type": "GROUP_MESSAGE",
  "requestId": null,
  "payload": {
    "messageId": "a0d16bb4-895a-4a4d-a48e-209e16f95e6b",
    "sender": {
      "userId": "4970d614-53fe-4da8-a9d1-87632410fcc0",
      "username": "vlad"
    },
    "groupId": "8d2f70a8-1997-4cbf-9ba1-c15d55ca4d84",
    "contentType": "TEXT",
    "content": "Всем привет!",
    "sentAt": "2026-11-24T18:00:00Z"
  }
}
```

Событие FILE_AVAILABLE — нужно для уведомления о доступном вложении.

Пример:
```json
{
  "version": 1,
  "type": "FILE_AVAILABLE",
  "requestId": null,
  "payload": {
    "messageId": "b57d6d11-e137-48e9-91f2-442dbacb1083",
    "fileId": "b57d6d11-e137-48e9-91f2-442dbacb1083",
    "sender": {
      "userId": "4970d614-53fe-4da8-a9d1-87632410fcc0",
      "username": "vlad"
    },
    "fileName": "report.pdf",
    "sizeBytes": 248193,
    "contentType": "application/pdf",
    "caption": "Посмотри этот документ",
    "deliveryMode": "DIRECT",
    "groupId": null,
    "downloadUrl": "/api/files/b57d6d11-e137-48e9-91f2-442dbacb1083",
    "sentAt": "2026-11-27T12:00:00Z"
  }
}
```

Сообщение ERROR — нужно для передачи ошибки обработки команды.

Пример:
```json
{
  "version": 1,
  "type": "ERROR",
  "requestId": "56b5258c-07a0-4e86-9dc8-00f3c749f2de",
  "payload": {
    "code": "USER_NOT_FOUND",
    "message": "User not found."
  }
}
```
