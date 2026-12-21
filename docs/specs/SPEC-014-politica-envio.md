# SPEC-014 — Política de envio e proteção do número

## Título

Regras de envio de mensagens: quem pode enviar, para quem e quando, em cada provedor

## Objetivo

Concentrar em um único serviço do backend a decisão de permitir ou bloquear cada mensagem de saída, considerando o provedor da conta, o perfil do usuário, o estado da conversa, a autorização do contato e limites de volume. Com essas regras, o sistema passa a permitir que a empresa inicie uma conversa com um contato que ainda não escreveu, de forma controlada.

## Problema

- Hoje qualquer usuário autenticado envia texto em qualquer conversa, e não existe como iniciar uma conversa: elas só nascem de mensagem recebida.
- O escritório precisa chamar o cliente primeiro em situações comuns, como pedir um documento ou avisar de um vencimento.
- Na Evolution (SPEC-013) nada impede tecnicamente a primeira mensagem para quem nunca escreveu, e esse é o comportamento que mais leva o WhatsApp a bloquear um número. A punição vem depois, sem aviso.
- Na Cloud API a regra é da própria Meta: texto livre só dentro de 24 horas depois da última mensagem do contato, e conversa iniciada pela empresa só com modelo aprovado. Hoje o backend tenta enviar e repassa o erro (SPEC-005, regra 4).
- Essas regras não podem depender do cuidado de cada funcionário.

## Escopo

- `PoliticaEnvioService`: avalia toda mensagem de saída e devolve permitido ou bloqueado, com um código de motivo.
- Endpoint para iniciar conversa com um contato (`POST /api/conversas`).
- Autorização de contato por WhatsApp e pedido de saída (opt-out) no contato, com registro de quem marcou e quando.
- Limites por conta: conversas iniciadas pela empresa em 24 horas e mensagens seguidas sem resposta.
- Campos de origem e de última mensagem recebida na conversa.
- Estado do envio na resposta da conversa, para a tela explicar por que o campo de texto está bloqueado.

## Fora do escopo

- Envio em lote, campanhas e lembretes automáticos. Quando existirem, terão spec própria e deverão usar fila com intervalo entre envios, teto diário e esta política.
- Modelos de mensagem da Meta (HSM). Aqui o sistema apenas bloqueia e explica; a spec de modelos libera o envio.
- Limites configuráveis por empresa pela tela. Os valores vêm da configuração da plataforma.
- Distribuição automática de conversas, respostas automáticas e IA.
- Mensagens enviadas direto pelo celular do escritório: não passam pelo sistema e não podem ser bloqueadas por ele (a SPEC-013 as registra).

## Atores

- Administrador/Gestor: inicia conversas e remove opt-out.
- Atendente/Profissional: responde conversas e registra autorização ou opt-out do contato.
- Sistema: aplica a política, registra a autorização implícita e detecta o pedido de saída.

## Entidades

### `contatos` (alterada)

| Campo | Tipo | Observações |
|---|---|---|
| whatsapp_consentimento_em | timestamptz | **novo**, nullable. Quando o contato autorizou receber mensagens |
| whatsapp_consentimento_origem | varchar(20) | **novo**, nullable. `CONTATO_INICIOU` ou `REGISTRO_MANUAL` |
| whatsapp_consentimento_por_usuario_id | uuid | **novo**, nullable. FK → usuarios.id (`SET NULL`). Quem registrou, quando manual |
| whatsapp_opt_out_em | timestamptz | **novo**, nullable. Quando o contato pediu para não receber mensagens |
| whatsapp_opt_out_origem | varchar(20) | **novo**, nullable. `MENSAGEM` ou `REGISTRO_MANUAL` |
| whatsapp_opt_out_por_usuario_id | uuid | **novo**, nullable. FK → usuarios.id (`SET NULL`) |

### `conversas` (alterada)

| Campo | Tipo | Observações |
|---|---|---|
| origem | varchar(10) | **novo**. `CONTATO` ou `EMPRESA` (quem enviou a primeira mensagem). Linhas existentes recebem `CONTATO` |
| iniciada_por_usuario_id | uuid | **novo**, nullable. FK → usuarios.id (`SET NULL`). Preenchido quando `origem = EMPRESA` |
| ultima_entrada_em | timestamptz | **novo**, nullable. Momento da última mensagem recebida do contato; nulo significa que o contato nunca escreveu. Linhas existentes são preenchidas pela migration a partir das mensagens de entrada |

## Relacionamentos

- `Usuario 1 — N Conversa` por `iniciada_por_usuario_id`.
- `Usuario 1 — N Contato` pelos campos de registro de autorização e de opt-out.

## Definições

- **Contato já escreveu:** `conversas.ultima_entrada_em` não é nulo.
- **Janela de 24 horas:** `ultima_entrada_em` há menos de 24 horas.
- **Conversa sem resposta:** `origem = EMPRESA` e `ultima_entrada_em` nulo.
- **Opt-out ativo:** `contatos.whatsapp_opt_out_em` não é nulo.

## Regras

**Gerais**

1. Toda mensagem de saída passa pelo `PoliticaEnvioService` antes de ser gravada. A tela apenas reflete a decisão; quem decide é o backend.
2. O perfil do usuário vem do JWT. Nenhum dado do corpo da requisição altera a decisão de permissão.
3. A conta precisa estar ativa e, na Evolution, `CONECTADA` (SPEC-013, regra 23).
4. Com opt-out ativo, só é permitido responder dentro da janela de 24 horas. Iniciar conversa e insistir ficam bloqueados nos dois provedores.

**Provedor `EVOLUTION`**

5. Contato já escreveu: qualquer usuário autenticado envia texto, a qualquer momento, respeitada a regra 4.
6. Iniciar conversa com contato que nunca escreveu para a conta exige, ao mesmo tempo:
   - perfil ADMINISTRADOR ou GESTOR;
   - contato com `whatsapp_consentimento_em` preenchido;
   - número confirmado como existente no WhatsApp pelo provedor;
   - menos de `LimiteNovasConversas24h` conversas com `origem = EMPRESA` criadas pela conta nas últimas 24 horas.
7. Em conversa sem resposta, a empresa envia no máximo `MaxMensagensSemResposta` mensagens no total, contando a primeira. Só ADMINISTRADOR e GESTOR enviam nesse estado. Mensagens com status `FALHOU` não contam.
8. Quando o contato responde, a conversa passa a seguir a regra 5.

**Provedor `META_CLOUD`**

9. Texto livre só com a janela de 24 horas aberta. Fora dela o backend bloqueia com o motivo `JANELA_FECHADA`, sem chamar a Meta. Esta regra substitui a regra 4 da SPEC-005.
10. Iniciar conversa fica bloqueado com o motivo `REQUER_MODELO` até existir a spec de modelos de mensagem.

**Autorização e opt-out**

11. A primeira mensagem recebida de um contato grava `whatsapp_consentimento_em`, com origem `CONTATO_INICIOU`, se o campo estiver vazio.
12. Qualquer usuário pode registrar a autorização manualmente no contato ("Cliente autorizou contato por WhatsApp"). O backend grava a data e o usuário; a data nunca vem do cliente da API.
13. Opt-out automático: mensagem recebida cujo texto inteiro, sem espaços nas pontas, sem acentos e sem diferenciar maiúsculas, seja `SAIR`, `PARAR` ou `STOP` grava o opt-out com origem `MENSAGEM`. Texto que apenas contenha essas palavras não conta.
14. Qualquer usuário pode marcar o opt-out manualmente. Só ADMINISTRADOR e GESTOR podem removê-lo.
15. O opt-out prevalece sobre a autorização e não apaga o registro dela.

**Limites**

16. `LimiteNovasConversas24h` (padrão 20) e `MaxMensagensSemResposta` (padrão 2) vêm da configuração da plataforma (`PoliticaEnvio`). São valores iniciais conservadores, sem base em regra publicada pelo WhatsApp, e devem ser ajustados com a experiência.
17. A tentativa de iniciar conversa conta para o limite mesmo que o envio falhe.
18. O limite é proteção, não cobrança: duas tentativas simultâneas podem ultrapassá-lo em uma unidade, e isso é aceito para não exigir bloqueio de transação.
19. Toda decisão de bloqueio é registrada em log estruturado com empresa, usuário, conversa ou contato e código do motivo, sem o texto da mensagem.

**Ordem de avaliação**

20. Quando mais de um motivo se aplica, a política devolve o primeiro desta ordem: `CONTA_DESCONECTADA`, `OPT_OUT`, `JANELA_FECHADA` ou `REQUER_MODELO`, `SEM_PERMISSAO`, `SEM_CONSENTIMENTO`, `AGUARDANDO_RESPOSTA`, `LIMITE_DIARIO`, `NUMERO_SEM_WHATSAPP`. A consulta ao provedor fica por último porque é a única que depende de chamada externa.

### Matriz de decisão

| Situação | EVOLUTION | META_CLOUD |
|---|---|---|
| Contato escreveu há menos de 24 horas | permitido | permitido |
| Contato escreveu há mais de 24 horas | permitido | `JANELA_FECHADA` |
| Contato nunca escreveu, primeira mensagem | regra 6 | `REQUER_MODELO` |
| Conversa sem resposta, nova mensagem | regra 7 | `REQUER_MODELO` |
| Opt-out ativo, fora da janela de 24 horas | `OPT_OUT` | `OPT_OUT` |

### Códigos de motivo

| Código | Significado para o usuário |
|---|---|
| `CONTA_DESCONECTADA` | O WhatsApp da empresa está desconectado |
| `JANELA_FECHADA` | Passaram 24 horas desde a última mensagem do contato |
| `REQUER_MODELO` | Nesta conexão, a empresa só inicia conversa com modelo aprovado |
| `SEM_PERMISSAO` | Só gestores podem iniciar ou insistir em uma conversa |
| `SEM_CONSENTIMENTO` | O contato ainda não tem autorização registrada |
| `OPT_OUT` | O contato pediu para não receber mensagens |
| `LIMITE_DIARIO` | O limite de novas conversas das últimas 24 horas foi atingido |
| `AGUARDANDO_RESPOSTA` | O contato ainda não respondeu às mensagens anteriores |
| `NUMERO_SEM_WHATSAPP` | O número não tem WhatsApp |

## Permissões

| Ação | ADMINISTRADOR | GESTOR | PROFISSIONAL | ATENDENTE |
|---|---|---|---|---|
| Responder conversa em que o contato já escreveu | sim | sim | sim | sim |
| Iniciar conversa | sim | sim | não | não |
| Enviar em conversa sem resposta | sim | sim | não | não |
| Registrar autorização do contato | sim | sim | sim | sim |
| Marcar opt-out | sim | sim | sim | sim |
| Remover opt-out | sim | sim | não | não |
| Ver o uso do limite diário | sim | sim | não | não |

## Endpoints

```text
POST  /api/conversas                              (inicia conversa: contatoId + texto)
GET   /api/conversas/{id}                         (existente; passa a incluir o bloco "envio")
POST  /api/conversas/{id}/mensagens               (existente; passa pela política)
GET   /api/conversas/politica-envio/resumo        (ADMINISTRADOR e GESTOR; uso do limite diário)
PATCH /api/contatos/{id}/whatsapp-consentimento   (registra ou retira a autorização manual)
PATCH /api/contatos/{id}/whatsapp-opt-out         (marca ou remove o opt-out)
```

Corpos principais:

```text
POST /api/conversas
  { contatoId, texto }
  → 201 { conversa, mensagem }

GET /api/conversas/{id}
  → 200 { ...campos atuais,
          envio: { permitido, codigo?, mensagem?, janelaExpiraEm? } }

GET /api/conversas/politica-envio/resumo
  → 200 { limiteNovasConversas24h, usadas, restantes }

Bloqueio pela política (qualquer envio)
  → { codigo: "JANELA_FECHADA", mensagem: "..." }
```

O bloco `envio` é calculado para o usuário autenticado e só é devolvido na consulta por id, não na listagem.

## Fluxo backend

```text
Responder
POST /api/conversas/{id}/mensagens
      ↓
Conversa é da empresa do JWT? → senão 404
      ↓
PoliticaEnvioService.Avaliar(conta, conversa, contato, usuário)
      ↓
Bloqueado → responde com o código do motivo, registra em log, nada é gravado
      ↓
Permitido → fluxo de envio da SPEC-013
```

```text
Iniciar conversa
POST /api/conversas
      ↓
Contato é da empresa do JWT? → senão 404
      ↓
Já existe conversa do contato nessa conta? → segue como "Responder"
      ↓
PoliticaEnvioService.AvaliarInicio(conta, contato, usuário)
      ↓
Bloqueado → código do motivo
      ↓
Provedor confirma que o número tem WhatsApp? → senão NUMERO_SEM_WHATSAPP
      ↓
Gravar Conversa (origem EMPRESA, iniciada_por_usuario_id, provider_chat_id)
      ↓
Gravar Mensagem e enviar (SPEC-013) → SignalR
```

```text
Mensagem recebida (complemento ao serviço compartilhado da SPEC-013)
      ↓
Atualizar conversas.ultima_entrada_em
      ↓
Contato sem autorização registrada? → gravar CONTATO_INICIOU
      ↓
Texto é exatamente SAIR, PARAR ou STOP? → gravar opt-out (MENSAGEM)
```

## Fluxo frontend

```text
Conversa aberta
      ↓
GET /api/conversas/{id} → bloco "envio"
      ↓
permitido = false → campo de texto desabilitado + frase do motivo
permitido = true e META_CLOUD → aviso discreto com o horário em que a janela fecha
      ↓
Envio recusado pelo backend → mostra a frase do motivo e recarrega o bloco "envio"
```

```text
Nova conversa (ADMINISTRADOR e GESTOR)
      ↓
Botão "Nova conversa" na lista de conversas e na ficha do contato
      ↓
Escolher o contato → mostra autorização, opt-out e conversas restantes hoje
      ↓
Sem autorização → oferece registrar a autorização antes de continuar
      ↓
Digitar a mensagem → POST /api/conversas
```

Na ficha do contato: caixa "Cliente autorizou contato por WhatsApp", com data e nome de quem registrou, e a marca "Não quer receber mensagens" quando há opt-out.

## UX desktop

- O motivo do bloqueio aparece no lugar do campo de texto, em uma frase, com a ação possível quando existir (por exemplo "Registrar autorização").
- "Nova conversa" abre um painel lateral com busca de contato, o estado da autorização e o contador "Restam 17 de 20 hoje".
- Conversas iniciadas pela empresa e ainda sem resposta aparecem na lista com a marca "aguardando resposta".

## UX mobile

- Mesmo comportamento em tela cheia: o painel de nova conversa vira uma tela própria, com botão de voltar.
- A frase do motivo fica fixa no rodapé, onde estaria o campo de texto.

## Segurança

- A decisão de envio usa apenas dados do banco e do JWT. Perfil, empresa, provedor e datas nunca são aceitos do cliente.
- `POST /api/conversas` valida que o contato pertence à empresa do JWT antes de qualquer outra checagem, e responde 404 para contato de outra empresa.
- Os endpoints de autorização e de opt-out gravam o usuário e a data no backend.
- O log de bloqueio não contém o texto da mensagem nem o telefone completo.
- Autorização e opt-out são dados pessoais do contato: seguem o mesmo isolamento por empresa dos demais campos de `contatos`.

## Performance

- A avaliação de resposta usa só campos já carregados da conversa e do contato, sem consulta extra.
- A contagem da regra 7 só roda em conversa sem resposta.
- Índice parcial em `conversas(whatsapp_conta_id, created_at)` para `origem = 'EMPRESA'`, usado na contagem do limite diário.
- O bloco `envio` não é calculado na listagem de conversas.

## Erros

| Cenário | Status |
|---|---|
| `SEM_PERMISSAO` | 403 |
| `LIMITE_DIARIO` | 429 |
| `CONTA_DESCONECTADA` | 409 |
| `JANELA_FECHADA`, `REQUER_MODELO`, `SEM_CONSENTIMENTO`, `OPT_OUT`, `AGUARDANDO_RESPOSTA`, `NUMERO_SEM_WHATSAPP` | 422 |
| Contato ou conversa de outra empresa | 404 |
| Texto vazio | 400 |

Todas as respostas de bloqueio trazem `codigo` e `mensagem`.

## Critérios de aceite

- [ ] Atendente responde normalmente uma conversa em que o contato já escreveu.
- [ ] Atendente não consegue iniciar conversa nem enviar em conversa sem resposta, mesmo chamando a API diretamente.
- [ ] Gestor inicia conversa com contato autorizado, e a conversa nasce com `origem = EMPRESA`.
- [ ] Sem autorização registrada, o início é bloqueado com `SEM_CONSENTIMENTO`.
- [ ] Depois de atingir o limite de 24 horas, o próximo início é bloqueado com `LIMITE_DIARIO`, e o contador da tela mostra zero.
- [ ] Na conversa sem resposta, a terceira mensagem é bloqueada com `AGUARDANDO_RESPOSTA`; depois que o contato responde, o envio volta a ser livre.
- [ ] Contato que envia "SAIR" fica com opt-out; "vou sair agora" não gera opt-out.
- [ ] Com opt-out ativo, só é possível responder dentro de 24 horas da última mensagem do contato.
- [ ] Em conta `META_CLOUD`, texto fora da janela é bloqueado com `JANELA_FECHADA` sem chamada à Meta, e o início de conversa é bloqueado com `REQUER_MODELO`.
- [ ] A tela mostra o motivo do bloqueio no lugar do campo de texto.
- [ ] Contato de outra empresa não pode ser usado para iniciar conversa.
- [ ] Conversas existentes antes da migration continuam respondíveis.

## Testes

- `PoliticaEnvioService`: um teste por linha da matriz de decisão, para cada provedor e cada perfil.
- Regra 6: cada condição isolada (perfil, autorização, número, limite) e todas atendidas.
- Regra 7: contagem ignora `FALHOU`; libera depois da resposta do contato.
- Limite de 24 horas: janela móvel (conversa criada há 23 horas conta, há 25 horas não conta).
- Opt-out automático: correspondência exata, com acento e caixa variados; frase que contém a palavra não dispara.
- Autorização implícita na primeira mensagem recebida; não sobrescreve registro manual anterior.
- `POST /api/conversas`: conversa já existente reaproveitada; contato de outra empresa responde 404; número sem WhatsApp não cria conversa.
- Perfil vindo do JWT: corpo da requisição tentando informar outro perfil é ignorado.
- Migration: `ultima_entrada_em` preenchido corretamente para conversas existentes; `origem = CONTATO` nas linhas antigas.

## Impacto em specs anteriores

- SPEC-003: `contatos` ganha os campos de autorização e de opt-out.
- SPEC-005: `conversas` ganha `origem`, `iniciada_por_usuario_id` e `ultima_entrada_em`; a regra 4 é substituída pela regra 9 desta spec; a permissão "qualquer usuário responde qualquer conversa" passa a valer só quando o contato já escreveu.
- SPEC-013: o fluxo de envio chama a política antes de gravar a mensagem.
