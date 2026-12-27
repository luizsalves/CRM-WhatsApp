# SPEC-013 — Conexão com o WhatsApp por QR code (Evolution API)

## Título

Evolution API como segundo provedor de WhatsApp (conexão por QR code), com troca para a Cloud API sem perder contatos nem histórico

## Objetivo

Permitir que uma empresa conecte ao WhatsCRM o número de WhatsApp que ela já usa, lendo um QR code, por meio de um servidor Evolution API hospedado pela própria plataforma. As mensagens chegam e são respondidas na mesma tela de Conversas da SPEC-005. A Cloud API da Meta (SPEC-004) continua existindo como provedor oficial, e a mesma conta pode trocar de provedor depois, mantendo contatos e conversas.

## Problema

- A entrada pela Cloud API exige conta Meta Business e, na forma como a SPEC-004 conecta (credenciais manuais), o número deixa de funcionar no aplicativo do celular. Para um escritório pequeno isso atrasa o primeiro uso.
- O caso de uso de entrada é "parar de atender pelo WhatsApp pessoal dos funcionários": o escritório quer manter o número que os clientes já conhecem e começar rápido.
- O código atual só conhece a Meta: `whatsapp_contas` exige `phone_number_id`, `waba_id` e token; o `ConversaService` chama `IWhatsAppCloudApiClient` diretamente; o webhook e o `WebhookProcessingService` leem só o formato da Meta.
- A Evolution API não é a API oficial. Ela se conecta como um aparelho vinculado (como o WhatsApp Web): o WhatsApp pode bloquear o número e a sessão pode cair. O produto precisa deixar isso explícito para quem conecta e reagir bem quando a conexão cai.

## Decisão registrada

O produto começa atendendo clientes pela Evolution API e migra para a Cloud API depois. Consequências assumidas:

- Sem custo por mensagem e sem aprovação da Meta na primeira fase; o número continua funcionando no celular do escritório.
- Risco de bloqueio do número e de queda de conexão, aceito pelo administrador da empresa no momento de conectar (regra 4).
- A Cloud API continua sendo o destino: tudo o que esta spec cria (conta, conversas, mensagens) precisa sobreviver à troca de provedor (regra 22).

## Termos

| Termo | Significado |
|---|---|
| Provedor | Caminho técnico até o WhatsApp: `META_CLOUD` (Cloud API oficial) ou `EVOLUTION` |
| Instância | Uma sessão de WhatsApp dentro do servidor Evolution; cada conta `EVOLUTION` tem exatamente uma |
| JID | Identificador de um chat no WhatsApp, por exemplo `5519999998888@s.whatsapp.net` |
| LID | Identificador interno que o WhatsApp usa no lugar do telefone em parte das mensagens (`...@lid`) |

## Escopo

- Campo `provedor` em `whatsapp_contas`, campos da Evolution e status de conexão.
- Abstração de provedor para envio, com duas implementações (Meta e Evolution).
- Cliente HTTP da Evolution API: criar instância, obter QR code, consultar estado, encerrar sessão, excluir instância e enviar texto.
- Fluxo de conexão por QR code em Configurações, com aceite do aviso de risco e conferência do número conectado.
- Endpoint de webhook da Evolution (mensagens, status de mensagens e estado da conexão), autenticado por segredo e idempotente.
- Extração do processamento de mensagem recebida (contato → conversa → mensagem) para um serviço independente de provedor, usado pelos dois webhooks.
- Registro das mensagens enviadas direto pelo celular do escritório.
- Aviso em tempo real quando a conexão cai e verificação periódica do estado.
- Troca de provedor `EVOLUTION` → `META_CLOUD` na mesma conta.
- Infraestrutura: serviço `evolution` no Docker Compose, acessível só pela rede interna.

## Fora do escopo

- Mídia (imagem, áudio, documento): continua como na SPEC-005 (só o `tipo` é guardado). Terá spec própria.
- Iniciar conversa com quem nunca escreveu, consentimento, opt-out e limites: SPEC-014. Até ela ser implementada, o sistema só responde conversas abertas pelo contato, porque não existe endpoint para iniciar conversa.
- Grupos do WhatsApp, listas de transmissão, status, chamadas, reações, edição e exclusão de mensagens.
- Importação do histórico antigo do aparelho.
- Mais de um número ativo por empresa (o modelo permite, o MVP usa um).
- Troca de provedor no sentido `META_CLOUD` → `EVOLUTION`.
- Integrações embutidas da Evolution (Typebot, Chatwoot, OpenAI e similares) e o modo em que a Evolution intermedeia a Cloud API (`WHATSAPP-BUSINESS`): o provedor Meta continua usando o `WhatsAppCloudApiClient` direto.
- Modelos de mensagem da Meta (HSM).

## Atores

- Administrador/Gestor da empresa: conecta, reconecta, desconecta e troca o provedor.
- Atendente/Profissional: responde conversas; vê apenas se a conexão está ativa.
- Servidor Evolution API: origem dos webhooks e destino dos envios.
- Operador da plataforma: hospeda o servidor Evolution e define suas credenciais.

## Entidades

### `whatsapp_contas` (alterada)

| Campo | Tipo | Observações |
|---|---|---|
| provedor | varchar(20) | **novo**. `META_CLOUD` ou `EVOLUTION`. Linhas existentes recebem `META_CLOUD` |
| phone_number_id | varchar(50) | passa a aceitar nulo; obrigatório quando `provedor = META_CLOUD` |
| waba_id | varchar(50) | passa a aceitar nulo; obrigatório quando `provedor = META_CLOUD` |
| access_token_criptografado | text | passa a aceitar nulo; obrigatório quando `provedor = META_CLOUD` |
| evolution_instancia | varchar(60) | **novo**, nullable. Nome da instância no servidor Evolution; obrigatório quando `provedor = EVOLUTION`; único |
| status_conexao | varchar(20) | **novo**. `CONECTADA`, `AGUARDANDO_QR`, `DESCONECTADA`. Linhas existentes recebem `CONECTADA` |
| status_conexao_em | timestamptz | **novo**. Momento da última mudança de status |
| motivo_desconexao | varchar(200) | **novo**, nullable. Texto técnico curto para suporte (nunca exibido cru ao usuário) |
| risco_aceito_por_usuario_id | uuid | **novo**, nullable. FK → usuarios.id. Quem aceitou o aviso de conexão não oficial |
| risco_aceito_em | timestamptz | **novo**, nullable |

Constraint `ck_whatsapp_contas_provedor`: quando `META_CLOUD`, os três campos da Meta são não nulos; quando `EVOLUTION`, `evolution_instancia` é não nulo.

`numero_exibicao` continua obrigatório nos dois provedores. Na Evolution ele é informado pelo administrador antes de conectar e conferido depois (regra 5).

### `conversas` (alterada)

| Campo | Tipo | Observações |
|---|---|---|
| provider_chat_id | varchar(100) | **novo**, nullable. JID de onde veio a última mensagem de entrada; destino das respostas pela Evolution |

### `mensagens` (alterada)

| Campo | Tipo | Observações |
|---|---|---|
| enviada_por_usuario_id | uuid | **novo**, nullable. FK → usuarios.id (`SET NULL`). Preenchido nas mensagens enviadas pelo sistema; nulo nas de entrada e nas enviadas direto pelo celular |

### `webhook_eventos` (sem mudança de estrutura)

O `provider_event_id` dos eventos da Evolution segue o formato da regra 8. O campo `apikey` do corpo do webhook é removido antes de gravar o `payload`.

## Relacionamentos

- `Empresa 1 — N WhatsappConta` (inalterado; uma ativa por empresa).
- `WhatsappConta (EVOLUTION) 1 — 1 instância` no servidor Evolution.
- `Usuario 1 — N Mensagem` por `enviada_por_usuario_id`.

## Regras

**Conta e conexão**

1. Cada empresa tem no máximo uma `WhatsappConta` ativa, de qualquer provedor. A regra é aplicada no serviço: não se cria índice único agora, porque a SPEC-004 permitia mais de uma linha ativa e o índice poderia falhar em bases existentes.
2. `evolution_instancia` é gerado pelo backend no formato `wc-{id da conta sem hífens}`. Nunca é aceito do cliente.
3. A URL do servidor Evolution, a chave global dele e o segredo do webhook vêm de configuração (variáveis de ambiente). Nunca vão para o banco, para o frontend ou para os logs.
4. Conectar pela Evolution exige que o administrador aceite o aviso: a conexão não é a API oficial do WhatsApp, o número pode ser bloqueado e a conexão pode cair. O backend grava quem aceitou e quando. Sem aceite, responde 400.
5. Conferência do número: quando a instância informa que conectou, o backend lê na Evolution o número dono da sessão e compara com `numero_exibicao` (só dígitos, com a tolerância da regra 12). Se for diferente, encerra a sessão, marca `DESCONECTADA` e informa o erro. A conta nunca fica conectada a um número diferente do informado.
6. A instância é criada com: grupos ignorados, sem sincronizar histórico, sem marcar mensagens como lidas automaticamente, sem rejeitar chamadas e sem "sempre online".
7. Criar a instância é idempotente: se ela já existir no servidor Evolution, o backend a reaproveita e pede um novo QR code.

**Webhook**

8. Idempotência pelo `provider_event_id`: `evo:{id da conta sem hífens}:{id da mensagem}` para mensagens e `evo:{id da conta sem hífens}:{id da mensagem}:{status}` para mudanças de status. Evento repetido responde 200 sem reprocessar.
9. Autenticação: o servidor Evolution envia o segredo em um cabeçalho configurado na criação da instância. O backend compara em tempo constante e responde 401 se faltar ou não bater.
10. A empresa é resolvida pelo nome da instância no corpo (`instance`) → `WhatsappConta` ativa com `provedor = EVOLUTION` → `EmpresaId`. Nunca por outro dado do corpo, de cabeçalho ou de query. Instância desconhecida: 200, com log de aviso.
11. Eventos tratados: `messages.upsert`, `messages.update` e `connection.update`. Os demais respondem 200 e são ignorados.
12. Números do Brasil (DDI 55): antes de criar contato, o backend procura o telefone nas duas formas, com e sem o nono dígito depois do DDD. Se achar na outra forma, reaproveita o contato e não reescreve o telefone gravado.
13. Mensagens ignoradas (não criam contato nem conversa): grupos (`@g.us`), transmissão e status (`@broadcast`), canais (`@newsletter`), mensagens de protocolo, reações e mensagens sem conteúdo.
14. Telefone do remetente: se o JID termina em `@s.whatsapp.net`, o telefone é `+` seguido dos dígitos. Se termina em `@lid`, o backend usa o campo alternativo que traz o JID com telefone. Se nenhum telefone puder ser obtido, o evento fica gravado com `processado = false`, nada é criado e o caso é registrado em log e em um contador visível ao operador. Nunca se cria contato com telefone inventado.
15. A cada mensagem de entrada, `conversas.provider_chat_id` recebe o JID de origem.

**Mensagens**

16. Mensagem de entrada segue o fluxo da SPEC-005 (contato, conversa, mensagem, não lidas, SignalR), pelo serviço compartilhado.
17. Mensagem com `fromMe = true` cujo id ainda não existe em `mensagens` daquela conta foi enviada pelo celular do escritório: é gravada como `SAIDA`, status `ENVIADA`, `enviada_por_usuario_id` nulo, atualiza a prévia da conversa e não soma em não lidas. A tela mostra "enviada pelo celular".
18. O eco de uma mensagem enviada pelo sistema não duplica: o backend casa pelo `provider_message_id`; se o eco chegar antes de o id ser gravado, casa com a mensagem `SAIDA` em `ENVIANDO` da mesma conversa, com o mesmo texto, criada nos últimos 60 segundos.
19. A busca de mensagem por `provider_message_id` é sempre limitada à conta (via conversa), nunca global.
20. Envio pela Evolution: o destino é `provider_chat_id` quando preenchido, senão o telefone do contato. Resposta 2xx significa "na fila": a mensagem fica `ENVIANDO` com o `provider_message_id` e só vira `ENVIADA` quando o webhook confirmar. Erro de conexão ou instância desconectada: `FALHOU`, com mensagem amigável. Número sem WhatsApp: `FALHOU`, com mensagem específica.
21. Status vindos do webhook: confirmação do servidor → `ENVIADA`; entregue → `ENTREGUE`; lida ou reproduzida → `LIDA`; erro → `FALHOU`. O status só avança (`ENVIANDO` → `ENVIADA` → `ENTREGUE` → `LIDA`); um `FALHOU` pode ser substituído por uma confirmação posterior.

**Estado e troca de provedor**

22. Troca `EVOLUTION` → `META_CLOUD` acontece na mesma linha de `whatsapp_contas`, e só se o número for o mesmo. O backend valida as credenciais lendo o número na Graph API, compara com `numero_exibicao`, grava os campos da Meta, encerra e exclui a instância na Evolution, limpa `evolution_instancia` e o `provider_chat_id` das conversas da conta. Contatos, conversas e mensagens permanecem.
23. Enviar exige `status_conexao = CONECTADA`. Caso contrário o backend responde 409 sem chamar o provedor.
24. `connection.update`: `open` → aplica a regra 5 e marca `CONECTADA`; `close` → `DESCONECTADA`, com o motivo; `connecting` → não altera. Toda mudança publica no SignalR o evento `whatsappConexaoAlterada`, só com o status, para o grupo da empresa.
25. Verificação periódica (a cada 5 minutos, um `BackgroundService`): uma chamada lista as instâncias e o backend corrige o status das contas `EVOLUTION`; instância inexistente vira `DESCONECTADA`. A mesma rotina marca como `FALHOU` as mensagens da Evolution paradas em `ENVIANDO` há mais de 10 minutos.
26. Desconectar pela tela: encerra a sessão e exclui a instância na Evolution, marca `ativo = false` e `DESCONECTADA`. Conversas e mensagens permanecem.
27. A tela de conexão exibe o aviso "Conexão por QR code via Evolution API", condição da licença do projeto (ver Riscos).

## Permissões

| Ação | ADMINISTRADOR | GESTOR | PROFISSIONAL | ATENDENTE |
|---|---|---|---|---|
| Conectar, reconectar, desconectar, trocar provedor | sim | sim | não | não |
| Ver o QR code | sim | sim | não | não |
| Ver se o WhatsApp está conectado | sim | sim | sim | sim |
| Responder conversas | sim | sim | sim | sim |

O webhook da Evolution não usa JWT. A proteção é o segredo da regra 9 somado ao isolamento de rede.

## Endpoints

```text
GET    /api/whatsapp-contas                       (existente; passa a devolver provedor e statusConexao)
POST   /api/whatsapp-contas                       (existente; cadastro pela Cloud API)
POST   /api/whatsapp-contas/evolution             (cria a conta e a instância; devolve o QR code)
GET    /api/whatsapp-contas/{id}/conexao          (status atual; QR code novo enquanto AGUARDANDO_QR)
POST   /api/whatsapp-contas/{id}/reconectar       (novo QR code para conta desconectada)
POST   /api/whatsapp-contas/{id}/trocar-provedor  (EVOLUTION → META_CLOUD)
DELETE /api/whatsapp-contas/{id}                  (existente; na Evolution também encerra a instância)
GET    /api/whatsapp-contas/status                (qualquer usuário autenticado; só provedor e statusConexao)

POST   /api/webhooks/evolution                    (interno; autenticado por segredo em cabeçalho)
```

Corpos principais:

```text
POST /api/whatsapp-contas/evolution
  { numeroExibicao: "+5519999998888", aceitoRiscoConexaoNaoOficial: true }
  → 201 { id, provedor: "EVOLUTION", statusConexao: "AGUARDANDO_QR", numeroExibicao, qrCodeBase64 }

GET /api/whatsapp-contas/{id}/conexao
  → 200 { statusConexao, qrCodeBase64?, mensagem? }

POST /api/whatsapp-contas/{id}/trocar-provedor
  { phoneNumberId, wabaId, accessToken }
  → 200 { id, provedor: "META_CLOUD", statusConexao: "CONECTADA", numeroExibicao }
```

Nenhuma resposta devolve o nome da instância, a chave da Evolution ou o token da Meta.

### Chamadas à Evolution API (série 2.x)

Todas levam o cabeçalho `apikey`.

| Operação | Chamada |
|---|---|
| Criar instância (com webhook e configurações) | `POST /instance/create` |
| Obter QR code / reconectar | `GET /instance/connect/{instancia}` |
| Estado da conexão | `GET /instance/connectionState/{instancia}` |
| Listar instâncias e ler o número conectado | `GET /instance/fetchInstances` |
| Encerrar sessão | `DELETE /instance/logout/{instancia}` |
| Excluir instância | `DELETE /instance/delete/{instancia}` |
| Enviar texto | `POST /message/sendText/{instancia}` |

Eventos assinados no webhook: `MESSAGES_UPSERT`, `MESSAGES_UPDATE` e `CONNECTION_UPDATE`. O corpo chega com `event`, `instance`, `data`, `date_time`, `server_url` e `apikey`.

Os nomes de campos mudam entre versões da Evolution (por exemplo `byEvents` e `webhook_by_events`). A implementação fixa uma versão e confere cada corpo contra a referência dessa versão.

## Fluxo backend

```text
Conectar
POST /api/whatsapp-contas/evolution
      ↓
Validar role, aceite do risco e número (E.164)
      ↓
Empresa já tem conta ativa? → 409 (exceto conta EVOLUTION desconectada, que é reaproveitada)
      ↓
Gravar WhatsappConta (EVOLUTION, AGUARDANDO_QR, instância gerada)
      ↓
Evolution: criar instância com webhook (URL interna + cabeçalho com segredo)
      ↓
Devolver QR code
      ↓
Webhook connection.update (open)
      ↓
Ler número conectado → confere com numero_exibicao?
      ↓
NÃO → encerrar sessão, DESCONECTADA, avisar
SIM → CONECTADA → SignalR "whatsappConexaoAlterada"
```

```text
Receber
Evolution envia POST /api/webhooks/evolution
      ↓
Segredo do cabeçalho inválido? → 401
      ↓
Resolver conta pela instância → EmpresaId
      ↓
Montar provider_event_id → já existe? → 200
      ↓
Persistir em webhook_eventos (sem o campo apikey)
      ↓
Traduzir o corpo para o modelo interno de mensagem recebida
      ↓
Serviço compartilhado: contato → conversa → mensagem → SignalR
      ↓
Marcar processado → 200
      ↓
Falha transitória (banco fora, por exemplo) → 5xx, para a Evolution reenviar
```

```text
Enviar
POST /api/conversas/{id}/mensagens
      ↓
Conversa é da empresa do JWT? → senão 404
      ↓
Conta CONECTADA? → senão 409
      ↓
Gravar Mensagem (SAIDA, ENVIANDO, enviada_por_usuario_id)
      ↓
Escolher o provedor pela conta → EnviarTexto
      ↓
META_CLOUD → ENVIADA (como hoje)
EVOLUTION  → ENVIANDO até o webhook confirmar
Falha      → FALHOU + erro tratado
      ↓
SignalR
```

Refatorações necessárias no código existente:

- `IWhatsAppProvedor` em `Integrations/WhatsApp/`, com `MetaCloudProvedor` (usa o `WhatsAppCloudApiClient` atual) e `EvolutionProvedor` (usa o novo `EvolutionApiClient`). O `ConversaService` deixa de chamar o cliente da Meta diretamente.
- O trecho de `WebhookProcessingService` que cria contato, conversa e mensagem vira um serviço próprio, chamado pelos dois webhooks. O tratamento do formato da Meta fica onde está.

## Fluxo frontend

```text
Configurações → WhatsApp
      ↓
Sem conta: escolher "QR code" ou "API oficial (Meta)"
      ↓
QR code: informar o número, ler e aceitar o aviso de risco → POST /evolution
      ↓
Mostrar o QR code e consultar /conexao a cada 3 segundos
      ↓
CONECTADA → "Conectado — +55 19 99999-8888" e botão Desconectar
Número diferente → erro explicando qual número deve ser lido
2 minutos sem leitura → "QR code expirado", botão "Gerar novo"
      ↓
Conta desconectada → botão Reconectar (novo QR code)
```

Na tela de Conversas, o evento `whatsappConexaoAlterada` e a consulta a `/api/whatsapp-contas/status` ao abrir a tela controlam uma faixa: "WhatsApp desconectado. Peça ao administrador para reconectar." Com a faixa visível, o campo de texto fica desabilitado.

## UX desktop

- Configurações: cartão único com o status em destaque (Conectado, Aguardando leitura, Desconectado), o número e a ação principal do momento.
- O QR code aparece no centro do cartão, com três passos numerados: abrir o WhatsApp no celular do escritório, entrar em Aparelhos conectados e apontar a câmera.
- Orientação fixa abaixo do QR code: usar um celular que fique no escritório, ligado e com internet. Se o aparelho passar cerca de 14 dias sem abrir o WhatsApp, a conexão cai.
- Mensagens enviadas pelo celular aparecem na conversa com a marca "enviada pelo celular".

## UX mobile

- Mesmo cartão, em uma coluna. O QR code ocupa a largura da tela, com a observação de que ele deve ser lido por outro aparelho.
- A faixa de desconexão fica fixa no topo da lista de conversas e da conversa aberta.

## Segurança

- Chave global da Evolution e segredo do webhook: apenas em variáveis de ambiente, nunca em log, resposta HTTP ou banco.
- O servidor Evolution não publica porta no host e não tem rota no Nginx. O painel dele só é alcançado por túnel SSH.
- O Nginx responde 404 para `/api/webhooks/evolution`: o endpoint só é alcançado pela rede interna do Docker. Se a Evolution rodar em outra máquina, esse bloqueio é removido de propósito e documentado; nesse caso HTTPS e o segredo são obrigatórios.
- Isolamento entre empresas: o nome da instância é gerado pelo backend e é o único dado usado para resolver a empresa no webhook. Toda leitura e escrita de conta continua filtrada pelo `EmpresaId` do JWT.
- O QR code só é entregue a ADMINISTRADOR e GESTOR da própria empresa e nunca é gravado em log.
- O banco da Evolution guarda as sessões de WhatsApp de todas as empresas. Quem lê esse banco consegue se passar pelos números conectados. Ele tem usuário e volume próprios, e entra na rotina de backup com o mesmo cuidado do banco principal.
- Minimização de dados: a Evolution é configurada para guardar o mínimo necessário para funcionar. Mensagens e contatos ficam no banco do WhatsCRM.
- Erros da Evolution nunca são repassados crus ao usuário.

## Infraestrutura

- Serviço `evolution` no `docker-compose.yml`, em um perfil opcional (`evolution`), com a imagem oficial do projeto em versão fixada (nunca `latest`).
- Banco PostgreSQL próprio para a Evolution, em contêiner e volume separados.
- Sem Redis: a Evolution roda com cache local, respeitando a proibição do `AGENTS.md`.
- Variáveis novas no `.env.example`, sem valores reais: `EVOLUTION_BASE_URL`, `EVOLUTION_API_KEY`, `EVOLUTION_WEBHOOK_SECRET` e as do banco da Evolution.
- Reenvio de webhook ligado na Evolution (variáveis `WEBHOOK_RETRY_*`), para cobrir reinícios da API.

## Performance

- Índice único em `whatsapp_contas(evolution_instancia)` para linhas não nulas.
- O webhook responde rápido: uma mensagem por evento, processamento síncrono simples, como na SPEC-004.
- `HttpClient` da Evolution com tempo limite de 10 segundos e sem repetição automática de envio (repetir envio duplicaria mensagem).
- A consulta do QR code só acontece com a tela de conexão aberta.
- A verificação periódica faz uma chamada por ciclo, independentemente do número de contas.

## Erros

| Cenário | Status |
|---|---|
| Aceite do risco ausente ou número inválido | 400 |
| Empresa já tem conta ativa | 409 |
| Servidor Evolution indisponível ao conectar | 502 (mensagem amigável) |
| Número conectado diferente do informado | conta fica `DESCONECTADA`; `/conexao` devolve a explicação |
| Envio com a conta desconectada | 409 |
| Envio para número sem WhatsApp | 422 |
| Falha da Evolution no envio | 502 (mensagem amigável) |
| Webhook sem segredo ou com segredo errado | 401 |
| Webhook de instância desconhecida | 200 (loga e ignora) |
| Webhook com falha transitória no processamento | 500 (a Evolution reenvia) |
| Troca de provedor com credenciais de outro número | 409 |

## Critérios de aceite

- [ ] Um administrador conecta um número lendo o QR code, sem digitar nenhum identificador técnico.
- [ ] Não é possível conectar sem aceitar o aviso de risco, e o aceite fica registrado com usuário e data.
- [ ] Ler o QR code com um número diferente do informado não deixa a conta conectada.
- [ ] Mensagem de texto recebida cria contato, conversa e mensagem, e aparece em tempo real.
- [ ] Resposta enviada pela tela chega ao WhatsApp do contato e o status evolui até entregue e lida.
- [ ] Mensagem enviada direto pelo celular aparece na conversa, sem duplicar as enviadas pelo sistema.
- [ ] Mensagens de grupo não criam contato nem conversa.
- [ ] Contato brasileiro cadastrado com o nono dígito não é duplicado quando o WhatsApp informa o número sem ele.
- [ ] Remetente identificado por LID é associado ao contato certo; sem telefone disponível, nada é criado e o caso fica registrado.
- [ ] Ao desconectar o aparelho, a faixa de aviso aparece em até 5 minutos e o envio é bloqueado com mensagem clara.
- [ ] Webhook sem o segredo é recusado com 401, e o endpoint não responde pelo Nginx.
- [ ] Evento repetido não gera mensagem duplicada.
- [ ] Empresa A nunca recebe mensagem, QR code ou status da instância da empresa B.
- [ ] Após a troca para a Cloud API, as conversas antigas continuam na mesma lista e recebem as mensagens novas.
- [ ] Chave da Evolution, segredo do webhook e nome da instância não aparecem em respostas da API nem em logs.
- [ ] A conexão pela Cloud API (SPEC-004) continua funcionando como antes.

## Testes

- `EvolutionApiClient` com `HttpMessageHandler` falso: criação, QR code, envio, número inexistente, tempo limite e erro 5xx.
- Webhook: segredo válido, inválido e ausente; resolução da empresa pela instância; instância desconhecida; idempotência; remoção do `apikey` do payload gravado.
- Tradução de `messages.upsert`: texto simples, texto estendido, grupo ignorado, transmissão ignorada, LID com telefone alternativo, LID sem telefone, `fromMe` vindo do celular, eco de mensagem do sistema (com e sem id já gravado).
- Nono dígito: contato existente nas duas formas, com DDD de 2 dígitos, e número de outro país inalterado.
- Status: mapeamento, avanço somente para frente e `FALHOU` substituído por confirmação.
- `connection.update`: `open` com número certo, `open` com número diferente, `close`.
- `ConversaService`: escolhe o provedor pela conta; bloqueia envio com conta desconectada; grava `enviada_por_usuario_id`; isolamento entre empresas.
- Troca de provedor: número igual preserva conversas; número diferente é recusado.
- Verificação periódica: corrige status divergente e marca `ENVIANDO` antigo como `FALHOU`.
- Migration: aplica sobre base com contas Meta existentes sem perda de dados; a constraint aceita as linhas antigas.

## Riscos e pontos a validar na implementação

| Ponto | O que fazer |
|---|---|
| Bloqueio do número pelo WhatsApp | Risco inerente à conexão não oficial. Mitigado pelo aceite (regra 4) e pela SPEC-014 |
| Campos do webhook e da criação de instância | Variam entre versões. Fixar a versão e validar com um número real antes de liberar |
| LID sem telefone | Há relatos de mensagens em que só o LID é informado. Medir a frequência no teste com número real e decidir se precisa de tratamento adicional |
| Envio preso em "na fila" | Há relato em versão 2.3.x de mensagens que não saem de pendente. Coberto pela regra 25; reavaliar a versão se ocorrer |
| Licença da Evolution API | Apache 2.0 com condições adicionais (aviso de uso e preservação de marca, segundo o README do projeto). Ler o arquivo LICENSE da versão fixada antes de cobrar pelo serviço |
| Ativação de licença da Evolution API | A partir da versão 2.4.0, a Evolution só responde depois de ativada no servidor de licenças da Evolution Foundation; sem ativar, devolve 503 (`LICENSE_REQUIRED`). A documentação do projeto diz que a ativação é gratuita e sem limite de instâncias. A chave usada em `EVOLUTION_API_KEY` passa a ser essa licença. Escolher a versão levando isso em conta, junto com os alertas de segurança publicados em 2026, e registrar que o servidor Evolution passa a depender de um serviço externo para iniciar |
| Mensagens perdidas com a API fora do ar | Coberto pelo reenvio de webhook. Se a versão fixada não reenviar, abrir spec de reconciliação |
| Celular do escritório usado para responder | Essas mensagens não passam pelas regras do sistema. A regra 17 as registra para o gestor enxergar |

## Impacto em specs anteriores

- SPEC-004: `whatsapp_contas` ganha `provedor` e os campos da Meta passam a ser obrigatórios só para `META_CLOUD`. As demais regras continuam valendo para esse provedor.
- SPEC-005: o envio passa pelo provedor da conta, e o status `ENVIANDO` passa a significar também "aceita pelo provedor, aguardando confirmação do WhatsApp".
- `ARCHITECTURE.md`, seção 12: passa a descrever os dois provedores.
