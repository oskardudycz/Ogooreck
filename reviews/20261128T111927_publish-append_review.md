# Review: publish and append in Given (Codex run)

Reviewed: the working tree diff on top of `8809753`. `plan.md` r13 has no step for this change, so the goal stated by Oskar was used as the step: "allow, as in the EventSourcing.JVM e-commerce samples, using publish and append in the tests setup", plus the MCP proposals in `mcp-improvements.md`. Reference: `EventSourcing.JVM/samples/e-commerce/src/test/java/io/eventdriven/testing/api/ApiE2ESpecification.java`. Earlier reviews of this change: None.

## Step

Checked: every tracked change in the diff (`.codex/config.toml`, `mdsnippets.json`, `README.md`/`mdsource/README.source.md`, `Ogooreck.Build/Program.cs`, `Ogooreck.csproj`, the skill `SKILL.md`/`SKILL.source.md`, core `ApiSpecification*.cs`, `SpecificationPluginRegistration.cs`, `SpecificationSettings.cs`, `StepContext.cs`, `TestStep.cs`, `WhenApiSpecificationBuilder.cs`, the Kafka/RabbitMQ/Marten plugin changes, `ShippingConsumer.cs`, the Api/BusinessLogic/Kafka/RabbitMQ/Wolverine test and fixture changes), all 16 untracked files, spec.md, qa.md (answers 4, 115, 116, 1101, 1145), plan.md step 2b, AGENTS.md, and the Java `publish`/`send`/`runOnly`, `Warehouse`, `PurchaseTests`, `RabbitMQMessageBus.send`. Ran `Ogooreck.Tests --filter Appending` (14 passed) and the `Ogooreck.Api.Tests` Appending/CustomPublishing/CartScenario tests (13 passed) on net11.0. Docker tests (Kafka, RabbitMQ, Marten) not run.

### Step-1. `SpecificationPluginRegistration.Json` is core code that only plugin tests run

Quote: `public JsonSerializerOptions Json => settings.RunningOrSelf.Json ?? ApiJsonSettings.FromServices(AppServices).Request;`. Only callers: `Ogooreck.Kafka/Decorating/KafkaPlugin.Decorating.cs:146` and `Ogooreck.RabbitMQ/RabbitMQPlugin.cs:130`. AGENTS.md: "A plug library's tests don't count for `Ogooreck`, so a library can't rely on another's tests."
Consequence: the getter and both sides of its `??` are uncovered in `Ogooreck`, so the 100% line and branch gate in `./build.sh test` fails.
Belongs to: implementation
Resolution: open

### Step-2. The packed skill now ships MarkdownSnippets markers, which reverses an agreed check

Quote: `Ogooreck.csproj` removes the `PackSkillsWithoutSnippetMarkers` target; `Program.cs` narrows the check to `string[] snippetLinks = ["<a id='snippet-", "<sup><a href="];`; the generated `SKILL.md` contains `<!-- snippet: ApiUsings -->` … `<!-- endSnippet -->`. qa 1145: "the packed file has no MarkdownSnippets markers".
Consequence: package consumers get snippet markers in the skill, and `test-skill` no longer guards the decided behaviour. AGENTS.md: "Never reverse a decision already agreed to … unless explicitly approved". Unrelated to publish/append.
Belongs to: implementation
Resolution: open

### Step-3. The append API is a set of public decisions that no spec, Q&A or Java code settles

Quote: new public `AppendToStream(Guid streamId, params object[] events)` / `AppendToStream(string streamId, …)`; `AppendingToStream(...)` on both specifications and on the registration; `AppendingToStreamWith<TAppender>(callback)`; `AppendingToStreamWith<TEventStore>() where TEventStore : class, IEventStore`; `public interface IEventStore`; `public sealed record AppendToStreamRequest(object StreamId, IReadOnlyList<object> Events, string Traceparent)`; Marten adds `services.TryAddScoped<IEventStore, MartenEventStore>()`. Java `runOnly` handles only `TestRequest`, `Attempt`, `Publish`, `TestAction` and `TracedStep`; no append step. spec.md:9 "Given steps describe what the outside world does"; spec.md:102 "production code never references anything Ogooreck ships". The skill's "Never write into the app's storage or call its services from a test." is deleted.
Consequence: four ways to configure appending (direct function, DI callback, DI `IEventStore`, an `IEventStore` override in the app's container), an `object StreamId` that only works as Guid or string (`(string)request.StreamId` in `MartenEventStore`), and the black-box rule dropped from the skill. All of it becomes 1.0 public API without a decision and diverges from the Java design the spec says to follow.
Belongs to: spec
Resolution: from the user: accepted: "Yes, it should, check what emmett allows." Emmett's in-process `ApiSpecification` seeds Given with `existingStream(streamId, events)`, appended through the real store and not counted as appended (`wrapEventStore.setup`); its `ApiE2ESpecification` takes requests only. The shape (`IEventStore`, `object StreamId`, four ways to configure) stays open under Standards-1.

### Step-4. Built-in Kafka and RabbitMQ publishers re-implement the app's routing; Java publishes through the app's own bus

Quote: `RabbitMQPlugin.PublishingTo(string exchange, Func<object, string>? routingKey = null, …)` with `route = routingKey ?? (message => message.GetType().Name)` and `BasicPublishAsync(…, false /* mandatory */, …)`; `[names.CorrelationId] = id` (same value as the message id); `KafkaPlugin.PublishingTo` uses key `_ => null!`. Java: `case Publish(var messages) -> messageBus.publish(messages)`, and `send` fails on a returned message (`failIfReturned`). spec.md:37 "through a publish function the user plugs in"; spec.md:392 defines `Json(...)` only as "JSON options for `Body(...)`".
Consequence: Ogooreck owns a second copy of routing, keys, headers and serialization that can drift from the app's publisher. A wrong RabbitMQ routing key is confirmed and dropped; Given passes and a later When fails with an unrelated-looking expectation. `Publishing_UsesCustomRoutingHeaders…` relies on the unroutable `"setup-only"`. Needs a decision on these defaults and on the wider meaning of `Json(...)`, or on making `PublishingWith<TPublisher>` (the app's own publisher, as in Java) the main path.
Belongs to: spec
Resolution: from the user: "Both. They could be also explicit on where they're publishing e.g. PublishToExchange PublishToTopic". Built-in publishers stay, next to the app's own publisher; names to make explicit. The silently dropped unroutable RabbitMQ publish stays open.

### Step-5. `Use(MartenPlugin)` now claims the specification's only append function

Quote: `registration.AppendingToStream((request, ct) => AppendToStream(registration, request, ct));` on every Marten `Register`; `SetAppendingToStream` throws "`{name} can't set the append function, because {existing.Name} already did: a specification has one append function.`"
Consequence: Marten used to only record and catch up. Now a spec with a direct `AppendingToStream(...)`, another store's plugin or a second Marten plugin throws at configuration. The "one function" rule exists for publishing only (spec.md:510) and is extended to appending, and to an existing plugin, without a decision.
Belongs to: spec
Resolution: open

### Step-6. The Wolverine fixture lost its message filter, and existing assertions changed with it

Quote: `Messaging.Wolverine = new WolverinePlugin().MessageTypes(type => type.Namespace == typeof(OrderPlaced).Namespace)` became `new()`. `ExpectPublished(new CartExpired(cartId))` became `ExpectPublished(new ExpireCart(cartId), new CartExpired(cartId))` (3 places); `ExpectPublished(new OrderPaid(orderId))` became `ExpectPublished(new PaymentConfirmed(orderId), new OrderPaid(orderId))`. README `WolverinePublish` moved from `ExpectPublished` to `ExpectCausation`.
Consequence: the goal didn't need it; the new Given-publish test uses `ProductAdded`, which passes with the filter. The fixture now records Wolverine commands and the test's own input, four guards assert different messages, and the README loses its only `MessageTypes(Func<Type,bool>)` example. `PublishedProducts_AppearInTheCartView` would also pass on HEAD (Given `Publish` and the Wolverine publish function already existed, plan 2b), so it documents but doesn't guard this change.
Belongs to: implementation
Resolution: open

### Step-7. Unrelated README, sample and fixture restructuring

Quote: "Setting up the app" table moved, "Scenarios" rewritten; BusinessLogic C# samples replaced by `snippet: EventSourcedIncidentTests` / `StateBasedIncidentTests` / `EventSourcedShoppingCartTests`; `BusinessLogicUsings` and `ApiUsings` regions; BusinessLogic tests reflowed to 80 columns; `ApiScenario` moved from `CartsApiTests` into `CartScenarioTests` with two new tests; Wolverine `AppApi`/`BareApp`/`ShopApi` moved from `base(spec => …)` to `public ShopApi() => Use(...)`.
Consequence: none of it is publish/append, `CartScenarioTests` passes without the change, and the diff is harder to review and revert. The README badge line is the one justified sync (it carries commit 8809753 into the README source).
Belongs to: implementation
Resolution: from the user: rejected: "I asked to add proper scenarios, not single step, as they don't make sense." The reviewers were not told about that request.

### Step-8. Every compile now regenerates the docs, and `dotnet build` no longer regenerates the skill

Quote: `Target("compile", dependsOn: ["clean", "docs"], …)`, where `docs` runs `dotnet tool restore`, `mdsnippets ../..` and `mdsnippets .`; root `mdsnippets.json` adds `"ExcludeMarkdownFiles": ["SKILL.source.md"]`; `MarkdownSnippets.MsBuild` in `Ogooreck.Api.Tests.csproj` still regenerates README during the build.
Consequence: `./build.sh test`, `pack` and every CI job add a tool restore and two mdsnippets runs before each compile, against the "cut total time" goal. `dotnet build` and the Stop hook no longer update `SKILL.md`, so it goes stale after a snippet edit until `./build.sh docs`. AGENTS.md still says `./build.sh docs` regenerates README.md only.
Belongs to: implementation
Resolution: from the user: rejected (compile cost): "that's the intention behind the md snippets, right?" Left open: `dotnet build` no longer regenerates `SKILL.md`, because the root `mdsnippets.json` now excludes `SKILL.source.md`.

### Step-9. Codex config auto-approves a tool that writes files

Quote: `[mcp_servers.ogooreck.tools.ogooreck_export_spans]` / `approval_mode = "approve"` in `.codex/config.toml`.
Consequence: unrelated to the goal; removes the approval for an MCP tool that writes span files in Codex sessions, with no Q&A entry behind it.
Belongs to: implementation
Resolution: open

### Step-10. RabbitMQ sample consumer fix and test, not linked to the goal

Quote: `ShippingConsumer.StopAsync` becomes `lock (stopGate) return stoppingTask ??= Stop();`, plus `OwnAppTests.StoppingAndDisposingTheAppTogether_Completes` (`await Task.WhenAll(host.StopAsync(ct), app.DisposeAsync().AsTask());`).
Consequence: a sample-app behaviour change (idempotent stop) with no recorded failure or Q&A entry. If it fixes a hang seen during this work, the spans or log and the reason should be recorded; otherwise it is an unasked change.
Belongs to: implementation
Resolution: from the user: accepted: "codex told there was a need bugfix". `OwnAppTests.StoppingAndDisposingTheAppTogether_Completes` guards it.

### Step-11. `mcp-improvements.md` is a proposal file in the repo root, and parts of it conflict with decisions

Quote: "These are proposals from the publish/append development run, not implemented changes." Conflicts: proposal 1 "Build once, then execute the selected tests without rebuilding" and first-class `framework`/`configuration` inputs vs qa 116 "`TestRunner` keeps building by default; `--no-build` … is passed through `arguments`"; proposal 4 moves MCP coverage to coverlet vs AGENTS.md (MCP uses Microsoft's collector, the build's check stays the reference) and the open question of moving the gate the other way; proposal 3 "Initially serialize run execution" vs the "cut total time" decision; proposal 5 "cancellation stops owned child processes" is already done (`process.Kill(entireProcessTree: true)`, qa 116). Proposal 1's ".NET 11 only" check agrees with the local net11.0-only rule.
Consequence: a loose root file that partly contradicts agreed MCP decisions could later be read as the plan. It belongs in `coverage-and-mcp-leftovers/` (todo or Q&A) or in issues, with the conflicts raised as questions.
Belongs to: qa
Resolution: from the user: rejected: "those are suggestions you should review and wage whether we should also do it". Weighed in the reply of 28 November 2026.

## Standards

Checked: every tracked file in the diff, all 16 untracked files, compared against `PublishRequest`/`PublishStep`/`Publishing(...)`/`Appending(...)`/`Recording(...)`, `KafkaPlugin.Decorating.cs`, `KafkaConsumingPlugin`, `WolverinePlugin` docs, `PluginTests.cs`, `SharedAppTests.cs`, `EventuallyTests.cs`, the Java `ApiE2ESpecification.java` (`publish`, `send`, `expectAppended`, `appended`; no append step), AGENTS.md, qa.md (answers 3, 4, 8, 843, 1101, 1145) and `coverage-and-mcp-leftovers/`. No build or test run. No code comments other than XML docs, and no monkey-patching.

### Standards-1. `IEventStore`, `MartenEventStore` and the DI registration are a second override mechanism the goal doesn't need, and the name clashes with Marten

Quote: `public interface IEventStore` (`Ogooreck/API/Events/IEventStore.cs`); `services.TryAddScoped<IEventStore, MartenEventStore>();` and `using IEventStore = Ogooreck.API.IEventStore;` (`MartenPlugin.cs`); `AppendingToStreamWith<TEventStore>() where TEventStore : class, IEventStore`; the Marten test also needs the alias. The same test file already overrides the append with a plain callback: `.AppendingToStreamWith<IDocumentStore>(async (store, request, token) => ...)`.
Consequence: breaks AGENTS.md "Do not introduce a new abstraction unless explicitly requested" and qa 3 "a core hook. Ogooreck should not need, or force, an adapter". The publish side is a plain function (`registration.Publishing((request, ct) => ...)`), and Marten can do the same from `AppServices`' `IDocumentStore`. There are now two ways to replace Marten's append, the plugin adds a type to the app's services, and `Ogooreck.API.IEventStore` clashes with `Marten.Events.IEventStore`, so files with both usings need an alias.
Belongs to: implementation
Resolution: open

### Standards-2. `AppendingToStream(...)` sits next to the existing `Appending(...)` recorder role, which means something else

Quote: existing `registration.Appending(Appended, Read, ...)` / `spec.Appending(Items, ...)` record appended events; new `registration.AppendingToStream((request, ct) => ...)` / `spec.AppendingToStream(...)` set the append function; folder `Ogooreck.Marten/Appending/` holds the append function; `AppendingTests` and `AppendingPluginTests` test the append function. README: "recorders (`Recording`, `Appending`), catch-up and a publish function".
Consequence: on one registration `Appending` and `AppendingToStream` do unrelated things, so a plugin author can pick the wrong one. The publish side keeps the roles apart (`Recording` records, `Publishing` publishes). qa 843 set the roles and qa 4 asks for names close to Java's; the step and configuration names need a decision.
Belongs to: qa
Resolution: open

### Standards-3. Kafka and RabbitMQ `PublishingTo(..., json, headers)` repeat the reader's `Json(...)`/`Headers(...)` with different defaults

Quote: `PublishingTo(string topic, Func<object, TKey> key, Func<object, TValue> value, MessageHeaders? headers = null)`; `PublishingTo(this KafkaPlugin<string,string> plugin, string topic, Func<object,string> key, JsonSerializerOptions? json = null, MessageHeaders? headers = null)`; `RabbitMQPlugin PublishingTo(string exchange, Func<object,string>? routingKey = null, JsonSerializerOptions? json = null, MessageHeaders? headers = null)`. Tests configure both sides: `.PublishingTo(topic, _ => id.ToString(), json, names).Headers(names).Json(json)`. Publisher defaults to `registration.Json`, reader to `JsonSerializerOptions.Web`.
Consequence: setting header names or JSON on one side only publishes messages the same plugin can't read back, and `ExpectPublished`/causation then fail with no clear cause. Breaks "no case the API allows by mistake" (qa 843). The plugin already holds the header names and JSON, so publishing can reuse them.
Belongs to: implementation
Resolution: open

### Standards-4. The new folders aren't in AGENTS.md, the twin of `PublishRequest` sits in another folder, and the tests and helpers don't follow the folder rules

Quote: `Ogooreck/API/Events/AppendToStreamRequest.cs` (while `PublishRequest.cs` and the appended-events recorder live in `API/Messages`); `Ogooreck.Kafka/Publishing`, `Ogooreck.RabbitMQ/Publishing`, `Ogooreck.Marten/Appending` not listed in AGENTS.md or CONTRIBUTING.md; Marten tests for `Appending` are in `Ogooreck.Marten.Tests/Orders/EventSetupTests.cs`; `Ogooreck.Kafka.Tests/Publishing/PublishingTests.cs` uses `using Ogooreck.Kafka.Tests.Decorating;` for `ExtraProducerPlugin`.
Consequence: breaks "A reader should find a feature, its tests and its helpers by following the same folder names", "A test project mirrors the folders of the code it tests" and "A helper shared across folders … goes to the project's root `Fixtures/`". The project-structure text is stale.
Belongs to: implementation
Resolution: open

### Standards-5. Append-function tests are duplicated and placed away from their publish counterparts

Quote: `Ogooreck.Api.Tests/API/Steps/AppendingTests.cs` has `ASecondAppendFunction_IsRejected` and `AppendingAfterTheFirstStep_IsRejected` checking only `Assert.Throws<InvalidOperationException>`; `Ogooreck.Tests/API/Steps/AppendingTests.cs` has the same names and also checks the message. Publish equivalents: `Ogooreck.Tests/API/Plugins/PluginTests.cs` (`directPublishingAfterAPlugin_throwsNamingBothSources`) and `Ogooreck.Api.Tests/API/Hosts/SharedAppTests.cs` (`With_SecondPublishingOfTheVariant_Throws`). The new `With_InheritsTheAppendFunction...` tests sit under `API/Steps`.
Consequence: two copies to keep in sync, the weaker one passes on any `InvalidOperationException`, and readers won't find the append tests next to the publish ones they mirror.
Belongs to: implementation
Resolution: open

### Standards-6. An agreed check on the packed skill was weakened without approval

Quote: `Program.cs` changes `markers = ["<!-- snippet:", "<!-- endSnippet", ...]` to `snippetLinks = ["<a id='snippet-", "<sup><a href="]`; `PackSkillsWithoutSnippetMarkers` removed from `Ogooreck.csproj`; second `src/dotnet/mdsnippets.json` (`"OmitSnippetLinks": true`); `compile` now `dependsOn: ["clean", "docs"]`. qa 1145: "the packed file has no MarkdownSnippets markers".
Consequence: same root cause as Step-2 and Step-8. The two `mdsnippets.json` files disagree on purpose (`OmitSnippetLinks`, crossed `ExcludeMarkdownFiles`), and AGENTS.md/CONTRIBUTING.md weren't updated.
Belongs to: qa
Resolution: open

### Standards-7. A rule in the shipped skill was removed

Quote: HEAD `SKILL.source.md:28`: "Set up state only through steps: `Request`, `Attempt` …, `Action` … and `Publish` (a message from another system). Never write into the app's storage or call its services from a test." Now: "Set up state through steps: … or `AppendToStream` … Configure publishing and appending through the plugins or the specification's DI callbacks".
Consequence: the skill agents install from the package no longer forbids writing into the app's storage from a test. Dropping a stated testing principle (black-box Given), rather than narrowing it, needs Oskar's decision.
Belongs to: qa
Resolution: open

### Standards-8. The Wolverine sample's recommended filter was removed and existing test expectations were changed

Quote: `new WolverinePlugin().MessageTypes(type => type.Namespace == typeof(OrderPlaced).Namespace)` became `new()` in the README snippet `WolverinePlugin`; four expectations changed (see Step-6); `ShopApi`/`AppApi`/`BareApp` moved to `public ShopApi() => Use(Messaging.Wolverine).Use(AppClock);`. `WolverinePlugin`'s doc still says "use `MessageTypes(Type[])` to keep only your messages".
Consequence: the README shows a Wolverine setup that ignores the plugin's documented advice, guarding tests were rewritten (AGENTS.md "Never reverse a decision … a test that guards it"), and the `WolverineShopApi` snippet's constructor style no longer matches the Kafka, RabbitMQ and Marten `ShopApi` snippets.
Belongs to: qa
Resolution: open

### Standards-9. The generated README has four paragraphs that end in a colon with nothing after them

Quote: `mdsource/README.source.md`: "The messages from Given don't count in the When expectations:", "Projection catch-up runs after the append, so the next request sees the updated view:", "a new message id and its correlation id:", "writes the recommended message headers with the step's trace context:", each followed by prose or a heading, not a `snippet:` (`README.md` lines 1178, 1243, 1308, 1367). "Writing a plugin" still lists only "recorders (`Recording`, `Appending`), catch-up and a publish function".
Consequence: the README promises samples that aren't there (the README rule: "Its code samples come from the sample tests"), and the plugin-authoring section doesn't mention the append function.
Belongs to: implementation
Resolution: open

### Standards-10. XML doc examples aren't taken from real tests and don't compile

Quote: `api.Given(AppendToStream("cart-123", new ProductAdded("socks"))).When(GetCart("cart-123"))` (no one-argument `ProductAdded`, no string `GetCart`); `registration.AppendingToStream((request, ct) => AppendToStore(registration.AppServices, request, ct))`; `registration.Publishing((request, ct) => PublishJson(request, registration.Json, ct))`. Neither `AppendToStore` nor `PublishJson` exists.
Consequence: AGENTS.md: the comment "shows a short `<example><code>` taken from a real test". These point callers at APIs that don't exist; real tests (`AppendingToAStringStream_RecordsTheEvents`, the Kafka/RabbitMQ `Register`) are available.
Belongs to: implementation
Resolution: open

### Standards-11. The diff includes unrelated changes

Quote: BusinessLogic README samples converted to snippets and tests reformatted with new regions; new `Carts/CartScenarioTests.cs`, `ApiScenario` removed from `CartsApiTests.cs`, README sections moved; `ShippingConsumer` `stopGate`/`stoppingTask` plus `OwnAppTests.StoppingAndDisposingTheAppTogether_Completes`; `.codex/config.toml` `approval_mode = "approve"` for `ogooreck_export_spans`.
Consequence: same as Step-7, Step-9 and Step-10. Breaks "NEVER make code changes that aren't directly related to the task … document it in a new issue" and the preference for small, removable changes.
Belongs to: implementation
Resolution: from the user: rejected for the README, BusinessLogic snippets and `CartScenarioTests` ("I asked to add proper scenarios") and for `ShippingConsumer` ("codex told there was a need bugfix"). Open: the `.codex/config.toml` auto-approval (Step-9).

### Standards-12. `mcp-improvements.md` is at the repository root, and the feature's decisions aren't in `qa.md`

Quote: "These are proposals from the publish/append development run, not implemented changes." Follow-up work lives in topic folders with `spec.md`/`plan.md`/`todo.md`/`progress.md` (`coverage-and-mcp-leftovers/`). `qa.md` has no entry for `AppendToStream`, `IEventStore`, `PublishingWith`, the removed skill rule or the Wolverine filter.
Consequence: the proposals sit outside the spec/todo flow, and the design decisions in Standards-1, 2, 6, 7 and 8 are recorded nowhere, so a later reader can't tell whether they were agreed.
Belongs to: implementation
Resolution: from the user: rejected (proposal file): "those are suggestions you should review and wage whether we should also do it". Open: the decisions of this change are not in `qa.md`.

Review: blocked
