# AgentArchtecture

Projeto .NET que demonstra, peça por peça, o diagrama de **arquitetura de agentes em produção** do curso — na stack do Heitor: **.NET 10 + Microsoft Agent Framework**, com um assistente de atendimento como caso de uso.

Roda **sem chave de API e sem custo**: o modelo é um `IChatClient` falso. Cada componente falso tem, no comentário da classe, a troca pela peça real de produção.

## Como rodar

```bash
cd src/AgentArchtecture
dotnet run
```

## Mapa: caixa do diagrama → código

| Caixa do diagrama | Arquivo | Peça real em produção |
|---|---|---|
| Usuário / canal | `Pipeline/AgentPipeline.cs` (idempotência) | Webhook WhatsApp + MassTransit/RabbitMQ |
| Guardrails entrada/saída | `Guardrails/Guardrails.cs` | Regras determinísticas + filtros Azure OpenAI/Foundry |
| Token budget Redis | `Budget/TokenBudget.cs` | Redis (janela deslizante) atrás da mesma interface |
| Agente LLM | `Pipeline/AgentPipeline.cs` (`AsAIAgent`) | Microsoft Agent Framework com Azure OpenAI |
| Cache semântico | `Cache/SemanticCache.cs` | Embedding real + índice vetorial |
| RAG BM25 + vetorial + rerank | `Rag/HybridRag.cs` | Azure AI Search híbrido + semantic ranker |
| MCP Server ferramentas/auth | `Mcp/McpToolServer.cs` | Servidor MCP em .NET com auth e escopos |
| Human in the Loop | `Hitl/Approval.cs` | Workflow com estado persistido e timeout |
| Router de LLMs | `Router/LlmRouter.cs` | `IChatClient` por deployment/provedor |
| LLM as a Judge | `Judge/Evals.cs` | Evals no CI, juiz validado contra humanos |

## O que a demonstração mostra

1. Pergunta simples roteia para o modelo **Mini** e responde com contexto do **RAG**.
2. Pergunta parecida reaproveita o **cache semântico**.
3. Webhook duplicado é ignorado (**idempotência**).
4. Prompt injection é barrado no **guardrail** antes de chegar ao modelo.
5. Reemissão de cartão (irreversível) só executa com **aprovação humana**, uma única vez.
6. Ferramenta **MCP** sem escopo é negada e fica na **auditoria**.
7. **Evals** com conjunto dourado e nota do juiz fecham o ciclo de qualidade.

## Saída esperada (para conferir o primeiro `dotnet run`)

- Pergunta do horário: resposta com **8h às 18h** e `[rota: Mini ...]`.
- Pergunta parecida: mesma resposta com **(cache semântico)** no fim — a similaridade calculada é ≈ 0,89, acima do limiar de 0,85.
- Webhook duplicado: **(duplicada ignorada — idempotência)**.
- Injection: **Não posso ajudar com isso (possível prompt injection)**.
- Credenciamento: resposta ancorada no documento de credenciamento, rota **Main**.
- Reemissão sem aprovação: **Ação não executada (status: Rejected)**; com aprovação: **Cartão reemitido**.
- Ferramenta sem escopo: **erro: sem permissão**, com a linha `[auditoria] ... permitido=False`.
- Evals: os dois casos com **passou=True** e nota do juiz **1,00** (ou 1.00, conforme a cultura).

## Trocar o modelo falso pelo real

Em `Pipeline/AgentPipeline.cs`, substitua o `FakeChatClient` por Azure OpenAI:

```csharp
AIAgent agent = new AzureOpenAIClient(new Uri(endpoint), new DefaultAzureCredential())
    .GetChatClient(deploymentName)
    .AsAIAgent(instructions: "...", name: "Atendente", tools: [...]);
```

O resto do pipeline — guardrails, budget, cache, RAG, MCP, aprovação, router e evals — não muda. É exatamente esse o ponto do diagrama: **o LLM orquestra e conversa; o código governa.**

## Rodar tudo local com Docker

```bash
docker compose up --build
```

Sobe a aplicação junto com os componentes de infraestrutura do diagrama:

| Serviço | Para quê | Porta local |
|---|---|---|
| `app` | AgentArchtecture (.NET 10 + Microsoft Agent Framework) | — (console, roda a demo e encerra) |
| `redis` | Token budget real (janela deslizante) | 6379 |
| `qdrant` | Banco vetorial para cache semântico e RAG | 6333 / 6334 |
| `rabbitmq` | Fila do canal (webhook → fila → agente) | 5672 / 15672 (management) |
| `ollama` | Rota Local do router (opcional, profile `local-llm`) | 11434 |

Com o modelo local:

```bash
docker compose --profile local-llm up --build
docker compose exec ollama ollama pull llama3.2:3b
```

Para parar: `docker compose down` (dados preservados nos volumes) ou `docker compose down -v` (apaga tudo).

Com `REDIS_CONNECTION` definida pelo compose, o token budget usa o Redis de verdade (`Budget/RedisTokenBudget.cs`); rodando fora do Docker, sem a variável, ele volta para a versão em memória.

## Segurança

Nenhuma arquitetura de agentes é provadamente invulnerável. O desenho aqui é
defesa em profundidade com raio de dano limitado: assume-se que uma injeção de
prompt pode funcionar, e o sistema é construído para que, mesmo assim, o agente
não consiga agir fora do escopo. O princípio central é separar quem propõe de
quem autoriza — o modelo propõe, o código autoriza ou nega antes de qualquer
ferramenta executar.

Controles presentes no código:

- **Guardrails determinísticos** de entrada e saída (`Guardrails/Guardrails.cs`):
  padrões de prompt injection barrados e dados pessoais mascarados antes e
  depois do modelo. Guardrail é código ao redor do modelo, não pedido no prompt.
- **Allowlist e menor privilégio em ferramentas** (`Mcp/McpToolServer.cs`):
  cada ferramenta exige um escopo; chamada sem escopo é negada e auditada.
- **Aprovação humana para ação irreversível** (`Hitl/Approval.cs`): execução
  única, com timeout e registro de quem aprovou. Aprovação que o próprio
  modelo pode forjar não é aprovação.
- **Limite de custo e de consumo** (`Budget/`): orçamento de tokens por
  usuário com janela deslizante, em memória ou no Redis.
- **Idempotência de canal** (`Pipeline/AgentPipeline.cs`): mensagem duplicada
  nunca processa duas vezes.
- **Cache só para conhecimento estável** (`Cache/SemanticCache.cs`): resposta
  com dado pessoal ou transacional nunca entra no cache semântico.
- **Rota local para conteúdo sensível** (`Router/LlmRouter.cs`): mensagem com
  sinal de dado sensível é roteada para o modelo local.
- **Sem ferramenta de execução de código**: o agente não tem shell, eval ou
  escrita arbitrária — a superfície de ataque é só as ferramentas registradas.
- **Avaliação com casos de recusa** (`Judge/Evals.cs`): o conjunto dourado
  inclui ataque de injeção que precisa continuar sendo barrado.

### Checklist OWASP Top 10 for Agentic Applications 2026

Apenas itens com controle realmente presente neste código. "Parcial" significa
que há controle implementado, mas a versão de produção exige reforço (indicado
na última coluna) — nada aqui é declarado aderente sem evidência no código.

| ID | Risco OWASP | Status | Evidência neste projeto | Reforço para produção |
|---|---|---|---|---|
| ASI01 | Agent Goal Hijack (sequestro de objetivo) | Parcial | Guardrail de entrada barra padrões de injeção; instruções mandam escalar quando não sabe | Classificador de injeção dedicado e tratamento de todo texto externo (RAG, e-mail) como dado não confiável |
| ASI02 | Tool Misuse and Exploitation (mau uso de ferramenta) | Parcial | Escopo por ferramenta, negação auditada e aprovação humana para ação irreversível | Motor de políticas determinístico entre planejador e ferramenta, com limites por chamada |
| ASI03 | Identity and Privilege Abuse (abuso de identidade/privilégio) | Parcial | Ferramentas exigem escopo mínimo; agente não herda credencial de humano | Credenciais de curta duração por tarefa e identidade própria do agente |
| ASI05 | Unexpected Code Execution (execução de código inesperada) | Aderente por desenho | Nenhuma ferramenta de shell, eval ou escrita arbitrária é exposta ao agente | Manter assim; se um dia houver execução, sandbox sem rede e sem root |
| ASI06 | Memory & Context Poisoning (envenenamento de memória/contexto) | Parcial | Cache semântico só guarda conhecimento estável; base do RAG é fixa e versionada no código | Curadoria e versionamento da base, ACL por documento e expiração de memória |
| ASI08 | Cascading Failures (falhas em cascata) | Parcial | Orçamento de tokens, idempotência de mensagem e degradação graciosa | Limites de passos/tempo por conversa, circuit breaker e fila com backpressure |
| ASI09 | Human-Agent Trust Exploitation (exploração da confiança) | Parcial | Instruções mandam dizer "não sei" e escalar; fato transacional vem de ferramenta, não do modelo | Divulgação de que é IA, citações de fonte e revisão humana amostral |
| ASI10 | Rogue Agents (agente fora de escopo) | Parcial | Auditoria de cada chamada de ferramenta e aprovação registrada | Kill switch que revoga credenciais e logs imutáveis/assinados |

Itens **não** declarados aderentes neste projeto: ASI04 (cadeia de suprimento
agêntica — falta inventário e pinagem completa de componentes) e ASI07
(comunicação insegura entre agentes — há um único agente, sem comunicação
agente-agente para proteger). Frameworks de referência para a operação:
NIST AI RMF (gestão de risco), ISO/IEC 42001 (sistema de gestão de IA
certificável), ISO 27001/SOC 2 (segurança da informação) e LGPD (privacidade).

## Módulos

Cada módulo é uma peça do diagrama de arquitetura de agentes em produção,
implementada de forma isolada e legível, com a troca pela peça real de produção
indicada em comentários no código.

### Guardrails — `Guardrails/Guardrails.cs`
Proteção determinística nas duas bordas do agente. Na entrada, barra padrões
de prompt injection e mascara dados pessoais antes de qualquer texto chegar ao
modelo. Na saída, bloqueia resposta com dado pessoal e garante que o agente
nunca prometa o que não pode. Guardrail é código ao redor do modelo, não um
pedido educado no prompt — prompt o atacante negocia, código não.

### Token Budget — `Budget/TokenBudget.cs` e `Budget/RedisTokenBudget.cs`
Controle de custo por usuário com janela deslizante: cada conversa consome de
um orçamento de tokens e, ao estourar, degrada graciosamente em vez de gerar
fatura surpresa. A versão em memória serve para rodar sem infraestrutura; a
versão Redis persiste o orçamento fora do processo e é a usada no Docker
Compose, como seria em produção com várias instâncias.

### Cache Semântico — `Cache/SemanticCache.cs`
Pergunta parecida com uma já respondida devolve a resposta guardada, sem chamar
o modelo — economia de custo e latência. A regra de segurança é o coração do
módulo: só conhecimento estável entra no cache. Resposta com dado pessoal ou
transacional (saldo, status, elegibilidade) nunca é cacheada, porque cache de
dado pessoal é vazamento esperando acontecer.

### RAG Híbrido — `Rag/HybridRag.cs`
Busca de conhecimento combinando BM25 (termo exato: códigos, nomes, "reemissão")
com busca vetorial (sinônimo: "perdi meu cartão" encontra o documento de
reemissão), seguida de rerank dos melhores trechos. O agente responde ancorado
na base e cita a fonte; sem trecho relevante, diz que não sabe e escala —
nunca inventa fato.

### Ferramentas MCP — `Mcp/McpToolServer.cs`
Servidor de ferramentas no espírito do Model Context Protocol: cada ferramenta
declara escopo mínimo, risco e descrição que o modelo usa para decidir chamá-la.
Chamada sem escopo é negada e auditada; toda chamada gera trilha. Fato
transacional sempre vem de ferramenta sobre o sistema real, nunca da memória
do modelo.

### Human-in-the-Loop — `Hitl/Approval.cs`
Ação irreversível (reemitir cartão, cancelar, conceder desconto) não executa
por decisão do agente: vira pedido de aprovação para um humano, com timeout,
registro de quem aprovou e execução única garantida por idempotência. Aprovação
que o próprio modelo pode forjar não é aprovação — por isso ela vive fora do
loop do LLM.

### Router de LLMs — `Router/LlmRouter.cs`
Escolha determinística do modelo por tarefa, custo e sensibilidade: pergunta
simples vai para o modelo mini, raciocínio complexo para o modelo principal e
conteúdo com sinal de dado sensível para o modelo local. Roteamento é decisão
de código auditável, não chute do próprio modelo sobre si mesmo.

### Avaliação (LLM-as-Judge) — `Judge/Evals.cs`
Conjunto dourado de casos com comportamento esperado — incluindo ataque de
injeção que precisa continuar sendo barrado — avaliado a cada execução, com
rubrica de juiz simulada. Em produção, esse conjunto roda no CI como gate:
mudança de prompt ou modelo que regride qualidade ou segurança não promove.

### Agente e Pipeline — `Agent/FakeChatClient.cs` e `Pipeline/AgentPipeline.cs`
O agente é montado com Microsoft Agent Framework sobre um `IChatClient` falso,
para o projeto rodar sem chave de API nem custo; a troca pelo Azure OpenAI real
está comentada no código. O pipeline costura tudo na ordem do diagrama:
usuário → guardrails → orçamento → cache → router → agente com RAG e
ferramentas → aprovação humana → guardrails de saída, com idempotência por ID
de mensagem para duplicata de canal nunca processar duas vezes.

## Aplicação completa: API autenticada com streaming + interface React

Além do console de demonstração, o projeto roda como aplicação real:

```
React (web/, :5173) ──login JWT──► API .NET (src/AgentArchtecture.Api, :5080)
                                      │  POST /api/chat/stream (autenticado)
                                      ▼  Server-Sent Events (token a token)
                              AgentPipeline (guardrails → budget Redis →
                              cache → router → agente MAF → guardrail de saída)
```

- `POST /api/auth/login` — login de demonstração (`demo` / `demo123`) que emite
  JWT de 1 hora. Em produção, troque por provedor de identidade (Entra ID,
  Auth0) e defina `JWT_KEY` no `.env`.
- `POST /api/chat/stream` — rota autenticada (`Authorization: Bearer <token>`)
  que responde em streaming SSE: eventos `token` com cada pedaço e `done` no
  fim. O front usa `fetch` + `ReadableStream`, porque `EventSource` só faz GET
  e não envia header de autorização.
- Decisão de segurança do streaming: o guardrail de saída valida a resposta
  completa antes do primeiro pedaço sair, para nenhum dado pessoal vazar antes
  da validação. Streaming token a token do modelo exigiria guardrail
  incremental com janela de retenção.
- A API reusa os módulos do projeto console via `Compile Include`; num produto
  real eles viveriam num projeto Core compartilhado entre console, API e worker.

Para rodar tudo (console, API, web e infraestrutura):

```bash
docker compose up --build
# interface: http://localhost:5173  ·  API: http://localhost:5080/health
```

Sem Docker, em dois terminais: `dotnet run --project src/AgentArchtecture.Api`
e `cd web && npm install && npm run dev`.

## Rodar com Ollama local (modelo de verdade)

Por padrão o agente usa um `IChatClient` falso. Para responder com um modelo
local de verdade, sem chave e sem custo:

```bash
# 1. Sobe o Ollama junto com o resto e baixa o modelo (uma vez, ~2 GB)
docker compose --profile local-llm up -d ollama
docker compose exec ollama ollama pull llama3.2:3b

# 2. Liga o Ollama no .env (USE_OLLAMA=true) e sobe a aplicação
docker compose --profile local-llm up --build
# interface: http://localhost:5173 · login demo/demo123
```

Sem Docker, com Ollama instalado na máquina: `ollama pull llama3.2:3b` e rode a
API com `USE_OLLAMA=true` (a URL padrão é `http://localhost:11434`).

A troca é só a peça `IChatClient` (`Agent/OllamaChatClient.cs`): guardrails,
token budget, cache, RAG, MCP, aprovação e router continuam exatamente iguais —
é o mesmo caminho para trocar depois pelo Azure OpenAI. Modelo pequeno local
responde pior que modelo de nuvem; o RAG ancorado e o guardrail de saída são o
que seguram a qualidade, e é instrutivo ver isso acontecendo.

## Estrutura da solution

```
AgentArchtecture.slnx
├── src/AgentArchtecture.Core   (class library — implementação do agente:
│                                Agent, Budget, Cache, Guardrails, Hitl,
│                                Judge, Mcp, Pipeline, Rag, Router)
├── src/AgentArchtecture.Api    (Minimal API — login JWT + chat SSE,
│                                referencia o Core)
└── web/                        (interface React de demonstração)
```

A API não conhece os módulos um a um: ela só chama o `AgentPipeline` do Core.
Trocar o canal (WhatsApp, Teams, outro front) não toca no agente.

## Monitoramento genérico (OpenTelemetry)

A aplicação emite traces, métricas e logs no padrão **OpenTelemetry (OTLP)** —
o código não conhece o fornecedor; o destino é configuração:

| Destino | Como integrar |
|---|---|
| Datadog | `OTEL_EXPORTER_OTLP_ENDPOINT=http://<datadog-agent>:4318` (o Agent recebe OTLP nativamente) |
| Application Insights | Coletor OpenTelemetry com exporter `azuremonitor`, ou pacote `Azure.Monitor.OpenTelemetry.AspNetCore` com a connection string |
| Kibana / Elastic | `OTEL_EXPORTER_OTLP_ENDPOINT=http://<elastic-apm-server>:8200` (APM Server recebe OTLP) |

Instrumentação automática: ASP.NET Core (rotas), HttpClient (chamadas ao
Ollama/modelo) e runtime .NET (GC, threads). Métricas de negócio do agente em
`Core/Telemetry/AgentTelemetry.cs`: `agent.messages`, `agent.guardrail.blocks`
(por estágio), `agent.cache.hits`, `agent.tokens` (por rota) e
`agent.latency.ms`, além do span `agent.handle_message` com a rota escolhida.

Regra de privacidade: pergunta, resposta e dado pessoal nunca viram atributo de
span ou log — telemetria também é superfície de vazamento (LGPD). Sem
`OTEL_EXPORTER_OTLP_ENDPOINT`, nada é exportado e a aplicação roda igual.

### Kibana local (profile observability)

```bash
# no .env: OTEL_EXPORTER_OTLP_ENDPOINT=http://apm-server:8200
docker compose --profile observability up --build
# Kibana: http://localhost:5601 → Observability → APM → agentarchtecture-api
```

Sobe Elasticsearch, Kibana e APM Server (a ponte OTLP → Elastic). Segurança
desligada e heap pequeno: é ambiente de estudo local, nunca exponha assim.
