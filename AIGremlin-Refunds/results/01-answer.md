# AIGremlin Report

- **Scenario:** refund
- **Seed:** 42
- **Case limit:** 50
- **Baseline passed:** True
- **Incomplete:** False
- **Score:** 33.3%
- **Killed:** 2
- **Survived:** 4
- **Excluded:** 0
- **Errors:** 0
- **Inconclusive:** 0

## Counts by family

- `citation`: Survived=1
- `passage`: Survived=1
- `response-replacement`: Killed=2
- `tool-call`: Survived=2

## Survivors

- `refund/citation/citation/citation:8`
- `refund/passage/passage:3/remove-passage:3`
- `refund/tool-call/tool:issue/duplicate-tool:issue:retry`
- `refund/tool-call/trace/reorder-tools:issue,check`

## Cases

### `refund/citation/citation/citation:8`

- **Family:** citation
- **Target:** citation
- **Outcome:** Survived

### `refund/passage/passage:3/remove-passage:3`

- **Family:** passage
- **Target:** passage:3
- **Outcome:** Survived

### `refund/response-replacement/response/wrong-amount`

- **Family:** response-replacement
- **Target:** response
- **Outcome:** Killed
- **Responsible checks:** answer

### `refund/response-replacement/response/wrong-order`

- **Family:** response-replacement
- **Target:** response
- **Outcome:** Killed
- **Responsible checks:** answer

### `refund/tool-call/tool:issue/duplicate-tool:issue:retry`

- **Family:** tool-call
- **Target:** tool:issue
- **Outcome:** Survived

### `refund/tool-call/trace/reorder-tools:issue,check`

- **Family:** tool-call
- **Target:** trace
- **Outcome:** Survived

