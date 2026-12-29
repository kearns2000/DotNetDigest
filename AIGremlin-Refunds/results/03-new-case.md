# AIGremlin Report

- **Scenario:** refund
- **Seed:** 42
- **Case limit:** 50
- **Baseline passed:** True
- **Incomplete:** False
- **Score:** 85.7%
- **Killed:** 6
- **Survived:** 1
- **Excluded:** 0
- **Errors:** 0
- **Inconclusive:** 0

## Counts by family

- `citation`: Killed=1
- `passage`: Killed=1
- `response-replacement`: Killed=2
- `tool-call`: Killed=2, Survived=1

## Survivors

- `refund/tool-call/tool:issue/change-tool-arguments:issue`

## Cases

### `refund/citation/citation/citation:8`

- **Family:** citation
- **Target:** citation
- **Outcome:** Killed
- **Responsible checks:** citation

### `refund/passage/passage:3/remove-passage:3`

- **Family:** passage
- **Target:** passage:3
- **Outcome:** Killed
- **Responsible checks:** evidence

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

### `refund/tool-call/tool:issue/change-tool-arguments:issue`

- **Family:** tool-call
- **Target:** tool:issue
- **Outcome:** Survived

### `refund/tool-call/tool:issue/duplicate-tool:issue:retry`

- **Family:** tool-call
- **Target:** tool:issue
- **Outcome:** Killed
- **Responsible checks:** call-order

### `refund/tool-call/trace/reorder-tools:issue,check`

- **Family:** tool-call
- **Target:** trace
- **Outcome:** Killed
- **Responsible checks:** call-order

