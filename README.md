# AgentArchtecture - Experimental

Projeto .NET que demonstra, peça por peça, o diagrama de **arquitetura de agentes em produção** do curso — na stack do Heitor: **.NET 10 + Microsoft Agent Framework**, com a sistema de atendimento como caso de uso.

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
    .AsAIAgent(instructions: "...", name: "App", tools: [...]);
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
