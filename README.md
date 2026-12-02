## Запуск

```bash
dotnet run --urls http://localhost:5000
```

WebSocket endpoint: `ws://localhost:5000/ws`. Обычный `GET /` возвращает JSON с адресом endpoint.

## Vue-интерфейс

Запустите сервер и клиент в двух терминалах. Для клиента нужен Node.js.

В первом терминале из корня проекта:

```bash
dotnet run --urls http://localhost:5000
```

Во втором терминале:

```bash
cd client
npm install
npm run dev
```
