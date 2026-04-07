---
title: DECA Lecture 2
subtitle: From instruction fields to execution over time
author: Thomas Clarke
---

# Lecture 2a — From Instruction Fields to Behaviour
<!-- Tree -->

## Recap

- Instruction = structured bits
- Instruction acts on state
- Instruction can be viewed as a function on state

## One machine, many instructions

- We do not want separate hardware for:
  - ADD
  - SUB
  - MOV
- One machine should implement many instructions

## Therefore the machine must choose behaviour

- Shared hardware must be configurable
- Different instruction fields must cause different behaviour

## Selection using a MUX

- A MUX chooses one value from several possibilities
- This is the basic idea of **selection**

```mermaid
flowchart LR
    A[input A] --> M[MUX]
    B[input B] --> M
    S[select] --> M
    M --> O[output]
```

## Why MUXes matter here

- If hardware can select between inputs or paths
- then one machine can realise multiple behaviours

## Functional blocks with selectable behaviour

- Example:
  - one ALU can do ADD or SUB
- It behaves differently depending on control inputs

## ALU example

- `op = 00` -> ADD
- `op = 01` -> SUB
- Same block
- Different function

## Register file addressing

- Instruction fields can act as addresses into a register file
- Example:
  - `rs = 1` -> read `R1`
  - `rt = 2` -> read `R2`
  - `rd = 3` -> write `R3`

## Working mental model of a register file

- Indexed storage
- Select one or more registers to read
- Select one register to write

```mermaid
flowchart LR
    A[read address rs] --> RF[register file]
    B[read address rt] --> RF
    C[write address rd] --> RF
    RF --> D[data out 1]
    RF --> E[data out 2]
```

## Instruction fields drive control

- Instruction bits are interpreted as control signals
- They configure the datapath

## What does “configure” mean?

- choose data sources
- choose operation
- choose destination
- choose whether something is written

## Example: same hardware, different configuration

- `opcode = ADD` -> ALU adds
- `opcode = SUB` -> ALU subtracts
- `rd, rs, rt` choose registers

## Datapath implements the instruction function

- Read state from registers
- Compute result
- Write result back

```mermaid
flowchart LR
    A[register file] --> B[ALU]
    B --> C[writeback]
```

## 2a summary

- One shared machine can implement many instructions
- Instruction fields configure hardware
- Datapath realises the instruction function

# Lecture 2b — Execution Over Time
<!-- Tree -->

## One instruction execution

- One instruction acts on one current state
- Produces one next state

## Single-cycle state update

- Abstractly:
  - `state_1 = f_instruction(state_0)`
- One instruction execution = one state update

## A sequence of instructions

- A program is not one instruction
- It is a sequence of instructions

## Program as repeated state update

- `state_{n+1} = f_instr[n](state_n)`
- Different instruction each cycle
- New state each cycle

## Execution over time

- Instructions are applied repeatedly
- State evolves over time

## We now need instruction selection

- Which instruction is current?
- How do we move to the next one?

## Program Counter (PC)

- There must be some way to identify the current instruction
- Later we will implement this with a Program Counter

## Putting the system together

- We need:
  - state
  - a function acting on state
  - control
  - an instruction source
  - instruction memory

## Memory appears here

- Instructions must come from somewhere
- For now:
  - treat instruction memory as a component that delivers one instruction each cycle

## Complete execution model

- instruction -> control
- control -> datapath
- datapath -> state update
- repeat

```mermaid
flowchart LR
    I[instruction] --> C[control]
    C --> D[datapath]
    D --> S[state update]
    S --> N[next state]
```

## Fetch, compute, update, repeat

- Fetch instruction
- Compute behaviour
- Update state
- Repeat

## A CPU is not an FSM? (careful version)

- In the strict mathematical sense, a CPU **is** a finite-state machine
- But the programmer's model is different:
  - behaviour comes from the instruction sequence
  - not from one fixed, hard-wired transition graph

## Why this distinction matters

- Autumn FSM thinking still matters
- But now:
  - instruction sequence drives behaviour
- Later:
  - multi-cycle instructions may require extra control states

## What is an ISA?

- The Instruction Set Architecture defines:
  - the instructions
  - their effects on state
  - how programs are expressed using them

## ISA as contract

- ISA describes **what the machine does**
- Datapath and control describe **how it is implemented**

## 2b summary

- A program is a sequence of instruction-controlled state updates
- CPU execution is repeated fetch / compute / update
- ISA is the programmer-visible description of the machine

# Lecture 2 — Closing
<!-- Tree -->

## Where we are now

- Instruction fields configure shared hardware
- Datapath implements instruction behaviour
- Programs are repeated state updates over time
- ISA names the abstract machine

## Looking forward

- We now have the abstract execution model
- Next we make datapath and control more concrete
