<script setup>
const props = defineProps({
  authMode: { type: String, required: true },
  status: { type: String, required: true },
  isConnected: { type: Boolean, required: true },
  isConnecting: { type: Boolean, required: true },
  userId: { type: String, required: true },
})

const emit = defineEmits(['submit', 'disconnect', 'change-auth-mode'])
const username = defineModel('username', { type: String, required: true })
const password = defineModel('password', { type: String, required: true })

/** Starts the selected auth flow or disconnects the current session. */
function submitAuth() {
  if (props.isConnected) {
    emit('disconnect')
    return
  }
  emit('submit', {
    username: username.value.trim(),
    password: password.value,
    mode: props.authMode,
  })
}

/** Requests an auth mode change only when the form can be edited. */
function requestAuthMode(mode) {
  if (props.isConnecting || props.isConnected) return
  emit('change-auth-mode', mode)
}
</script>

<template>
  <aside class="setup-card">
    <h1 style="margin-bottom: 8%;">Подключение</h1>


    <div class="auth-mode-switch" role="group" aria-label="Режим учётной записи">
      <button type="button" :class="{ active: props.authMode === 'login' }" :disabled="props.isConnecting || props.isConnected" @click="requestAuthMode('login')">Вход</button>
      <button type="button" :class="{ active: props.authMode === 'signup' }" :disabled="props.isConnecting || props.isConnected" @click="requestAuthMode('signup')">Регистрация</button>
    </div>

    <form class="connect-form" @submit.prevent="submitAuth">
      <label for="username">Ваше имя</label>
      <div class="input-with-icon">
        <span class="input-icon" aria-hidden="true"></span>
        <input
          id="username"
          v-model="username"
          autocomplete="nickname"
          maxlength="40"
          :disabled="props.isConnecting || props.isConnected"
        />
      </div>

      <label for="password">Пароль</label>
      <input
        id="password"
        v-model="password"
        type="password"
        :autocomplete="props.authMode === 'signup' ? 'new-password' : 'current-password'"
        :disabled="props.isConnecting || props.isConnected"
      />
      <p></p>

      <label v-if="props.isConnected" for="user-id">Ваш ID для сообщений</label>
      <input v-if="props.isConnected" id="user-id" :value="props.userId" readonly @focus="$event.target.select()" />

      <button style="margin-top: 5%;" class="connect-button" :class="{ 'is-disconnect': props.isConnected }" type="submit" :disabled="props.isConnecting">
        <span v-if="props.isConnecting" class="button-spinner" />
        <span v-else class="button-indicator" />
        {{ props.isConnected ? 'Отключиться' : props.status === 'disconnecting' ? 'Отключаемся…' : props.status === 'authenticating' ? 'Проверяем вход…' : props.status === 'connecting' ? 'Подключаемся…' : props.authMode === 'signup' ? 'Создать аккаунт' : 'Войти' }}
      </button>
    </form>
  </aside>
</template>

<style scoped>
.setup-card {
  align-self: start;
  padding: 16px;
  border: 1px solid var(--line);
  border-radius: 4px;
  background: var(--surface);
}

.setup-card h1 {
  margin-bottom: 12px !important;
  color: var(--ink);
  font-size: 20px;
  font-weight: 600;
}

.card-description { margin-bottom: 16px; color: var(--muted); font-size: 13px; }
.auth-mode-switch {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 4px;
  margin: 0 0 16px;
  padding: 4px;
  border: 1px solid var(--line);
  border-radius: 4px;
  background: var(--surface-soft);
}
.auth-mode-switch button {
  min-height: 34px;
  border: 1px solid transparent;
  border-radius: 2px;
  background: transparent;
  color: var(--muted);
}
.auth-mode-switch button.active { border-color: var(--line); background: #303030; color: var(--ink); }
.auth-mode-switch button:disabled { opacity: 0.55; }

.connect-form { display: flex; flex-direction: column; }
.connect-form label {
  margin: 0 0 6px;
  color: var(--muted);
  font-size: 13px;
}
.connect-form input {
  width: 100%;
  min-height: 38px;
  padding: 7px 9px;
  border: 1px solid var(--line);
  border-radius: 3px;
  background: #111;
  color: var(--ink);
}
.connect-form input::placeholder { color: #777; }
.connect-form input:focus { border-color: #777; outline: none; }
.connect-form input:disabled { color: var(--subtle); background: #191919; }
.connect-form > p { display: none; }
.input-with-icon { position: relative; margin-bottom: 12px; }
.input-with-icon input { padding-left: 9px; }
.input-icon { display: none; }
.field-hint { margin: 6px 0 12px; color: var(--subtle); font-size: 12px; }

.connect-button {
  display: flex;
  min-height: 38px;
  align-items: center;
  justify-content: center;
  gap: 8px;
  width: 100%;
  margin-top: 12px !important;
  padding: 6px 10px;
  border: 1px solid #4a4a4a;
  border-radius: 3px;
  background: #333;
  color: var(--ink);
  font-size: 13px;
}
.connect-button:hover:not(:disabled) { background: #3c3c3c; }
.connect-button:disabled { opacity: 0.6; }
.connect-button.is-disconnect { border-color: #514040; background: #302424; color: #d2b3b3; }
.button-indicator { width: 7px; height: 7px; border-radius: 50%; background: currentColor; }
.button-spinner { width: 13px; height: 13px; border: 2px solid #666; border-top-color: #ddd; border-radius: 50%; animation: spin 0.8s linear infinite; }
</style>
