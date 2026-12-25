# multirepo-factory-poc-background-service

Keeps the todo list short: every 5 seconds it asks the API for todos and archives those completed more
than 30 seconds ago. Normally started by
[multirepo-factory-poc-orchestrator](https://github.com/haapanen/multirepo-factory-poc-orchestrator).

Both times can be changed in `src/TodoArchiver/appsettings.json`.

Run the tests with `./check`.
