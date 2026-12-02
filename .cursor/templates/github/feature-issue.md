# Feature issue
Labels: `enhancement`, `статус: очередь`. Sub-issue of its epic. «Приоритет» set at once. Rules: [feature](../../elements/issues/feature.md).

Title: `разработка(<сервис>): <результат кратко>`.

```markdown
## Зачем
<связь с ожиданием эпика, одним абзацем>

## Что сделать
Пройти маршрут фичи. Тонкое ТЗ на странице фичи. Архитектура на странице эпика.

Вид: <фронт | бэк | документация>
Размер: <Малая | Крупная>
Тесты: <без новых | поправить существующие | сначала сценарии>

## Критерии приёмки
- [ ] <проверяемый результат среза>
- [ ] Политика тестов соблюдена
- [ ] Названные страницы `Doc-` актуальны (или «вики не затронута»)

## Связи
- Эпик: #NN, [Epic-<Name>](https://github.com/PlutoGr/TravelAgency/wiki/Epic-<Name>)
- Страница: [Feature-<Name>](https://github.com/PlutoGr/TravelAgency/wiki/Feature-<Name>)
```
For `Вид: фронт`, the change list is «Что меняем» on the feature page. «Что сделать» in this issue still points at that page and does not replace it. The criteria are that list plus the eye check in [Приёмка](../../lifecycle/11-deploy-and-acceptance.md). A check that the screens merely open is not acceptance.
