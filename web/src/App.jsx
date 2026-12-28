import { useRef, useState } from 'react';

const API = import.meta.env.VITE_API_URL ?? 'http://localhost:5080';

export default function App() {
  const [token, setToken] = useState(null);
  const [messages, setMessages] = useState([]);
  const [input, setInput] = useState('');
  const [busy, setBusy] = useState(false);
  const bottomRef = useRef(null);

  async function login() {
    const res = await fetch(`${API}/api/auth/login`, {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ username: 'demo', password: 'demo123' }),
    });
    if (!res.ok) return alert('Login falhou — a API está de pé?');
    setToken((await res.json()).token);
  }

  async function send(e) {
    e.preventDefault();
    const text = input.trim();
    if (!text || busy) return;
    setInput(''); setBusy(true);
    setMessages(m => [...m, { role: 'user', text }, { role: 'agent', text: '' }]);
    try {
      // Streaming via fetch + ReadableStream: EventSource não manda
      // header Authorization nem faz POST.
      const res = await fetch(`${API}/api/chat/stream`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` },
        body: JSON.stringify({ message: text }),
      });
      if (!res.ok) throw new Error(`HTTP ${res.status}`);
      const reader = res.body.getReader();
      const decoder = new TextDecoder();
      let buffer = '';
      for (;;) {
        const { done, value } = await reader.read();
        if (done) break;
        buffer += decoder.decode(value, { stream: true });
        const events = buffer.split('\n\n'); buffer = events.pop();
        for (const evt of events) {
          const data = evt.split('\n').find(l => l.startsWith('data: '))?.slice(6);
          if (!data || data === '{}') continue;
          const { token: chunk } = JSON.parse(data);
          setMessages(m => {
            const copy = [...m];
            copy[copy.length - 1] = { ...copy[copy.length - 1], text: copy[copy.length - 1].text + chunk };
            return copy;
          });
          bottomRef.current?.scrollIntoView({ behavior: 'smooth' });
        }
      }
    } catch (err) {
      setMessages(m => [...m, { role: 'agent', text: `Erro: ${err.message}` }]);
    } finally { setBusy(false); }
  }

  if (!token) return (
    <main className="login">
      <h1>AgentArchtecture</h1>
      <p>Chat de demonstração com streaming e rota autenticada (JWT).</p>
      <button onClick={login}>Entrar como demo</button>
    </main>
  );

  return (
    <main className="chat">
      <header><h1>Atendente — AgentArchtecture</h1></header>
      <section className="messages">
        {messages.map((m, i) => <div key={i} className={`msg ${m.role}`}>{m.text || '…'}</div>)}
        <div ref={bottomRef} />
      </section>
      <form onSubmit={send}>
        <input value={input} onChange={e => setInput(e.target.value)}
          placeholder="Pergunte: qual o horário de atendimento?" autoFocus />
        <button disabled={busy}>{busy ? 'Respondendo…' : 'Enviar'}</button>
      </form>
    </main>
  );
}
