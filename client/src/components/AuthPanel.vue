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
      <p v-if="props.isConnected" class="field-hint">Передайте этот ID собеседнику для личной переписки.</p>

      <button class="connect-button" :class="{ 'is-disconnect': props.isConnected }" type="submit" :disabled="props.isConnecting">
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
  padding: 27px 24px 24px;
  border: 1px solid rgba(255, 255, 255, 0.035);
  border-radius: 22px;
  background: linear-gradient(160deg, rgba(25, 29, 37, 0.97), rgba(18, 21, 27, 0.98));
  box-shadow: 0 24px 70px rgba(0, 0, 0, 0.22);
}
.setup-card > .card-eyebrow { margin: 0 0 13px; }
.card-eyebrow > span { margin-right: 7px; color: var(--accent-bright); }
.setup-card h1 { margin-bottom: 8px; color: #f1f1f7; font: 800 23px 'Manrope', sans-serif; letter-spacing: -0.8px; }
.card-description { margin-bottom: 24px; color: var(--muted); font-size: 12px; line-height: 1.65; }

.auth-mode-switch { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 3px; margin: -10px 0 18px; padding: 4px; border-radius: 11px; background: #101319; box-shadow: inset 0 1px 4px rgba(0, 0, 0, 0.38); }
.auth-mode-switch button { height: 34px; border: 0; border-radius: 8px; background: transparent; color: #7e8795; font-size: 11px; font-weight: 700; transition: color 0.18s, background 0.18s, box-shadow 0.18s; }
.auth-mode-switch button:hover:not(:disabled) { color: #d7d9e3; }
.auth-mode-switch button.active { background: #242333; color: #c2baff; box-shadow: 0 4px 12px rgba(0, 0, 0, 0.2); }
.auth-mode-switch button:disabled { cursor: not-allowed; opacity: 0.58; }

.connect-form { display: flex; flex-direction: column; }
.connect-form label { margin: 0 0 8px; color: #aeb4bf; font-size: 11px; font-weight: 700; }
.connect-form input {
  width: 100%;
  height: 43px;
  padding: 0 12px;
  border: 1px solid transparent;
  border-radius: 11px;
  outline: none;
  background: #101319;
  color: #e8eaf0;
  font-size: 12px;
  box-shadow: inset 0 1px 5px rgba(0, 0, 0, 0.2);
  transition: background 0.18s, box-shadow 0.18s;
}
.connect-form input::placeholder { color: #596271; }
.connect-form input:focus { background: #141821; box-shadow: 0 0 0 3px rgba(139, 124, 255, 0.14); }
.connect-form input:disabled { color: #77808d; background: #15181e; }
.input-with-icon { position: relative; margin-bottom: 18px; }
.input-with-icon input { padding-left: 37px; }
.input-icon { position: absolute; top: 11px; left: 13px; color: #767f8d; font-size: 14px; font-weight: 700; }
.field-hint { margin: 7px 0 18px; color: #6f7886; font-size: 10px; line-height: 1.55; }
.connect-button { display: flex; align-items: center; justify-content: center; gap: 9px; width: 100%; height: 44px; border: 0; border-radius: 11px; background: linear-gradient(110deg, #8878ff, #7062e9); color: #fff; font-size: 12px; font-weight: 750; box-shadow: 0 8px 24px rgba(116, 97, 240, 0.2); transition: filter 0.18s, transform 0.18s; }
.connect-button:hover:not(:disabled) { filter: brightness(1.1); transform: translateY(-1px); }
.connect-button:disabled { opacity: 0.62; }
.connect-button.is-disconnect { background: #241a20; color: #ef9ba1; box-shadow: none; }
.connect-button.is-disconnect:hover { background: #302027; }
.button-indicator { width: 7px; height: 7px; border-radius: 50%; background: currentColor; }
.button-spinner { width: 13px; height: 13px; border: 2px solid rgba(255, 255, 255, 0.35); border-top-color: #fff; border-radius: 50%; animation: spin 0.7s linear infinite; }
</style>
