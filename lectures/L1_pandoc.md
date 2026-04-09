---
title: DECA Part 2
subtitle: Computer Architecture
author: Thomas Clarke
---

## This term: examine in detail the EEP1 CPU

- What is EEP1?
  - Digital hardware implemented in Issie
  - EEP1 is A fully functional Computer Architecture


---

<!-- colwidth=35  -->

![][EEP1-tree.png]

## What is computer architecture?

- Provisional answer:
  - digital hardware that executes *instructions*
- Key question for this lecture:
  - **what is an instruction?**

# Lecture 1: What is an Instruction?
<!-- Tree -->



## Bits have no inherent meaning

- Example bit pattern:
  - `1011001000110101`
- Question:
  - what does it mean?
- Answer:
  - **nothing yet**

## Meaning requires interpretation

- The same bits can mean different things
- Meaning comes from:
  - how we **interpret**
  - how we **structure**

## Example: one bit pattern, many interpretations

- As one 16-bit unsigned number
- As one 16-bit signed number
- As several fields
- Later:
  - as an instruction

## Structure creates meaning

- CPUs do not treat an instruction as an undivided blob
- They split it into fields

```mermaid
flowchart LR
    A[16-bit pattern] --> B[split into fields]
    B --> C[opcode]
    B --> D[operand field]
    B --> E[operand field]
    B --> F[operand field]
```

## Instruction format

- Example format:
  - `[opcode | rd | rs | rt]`
- Now the bits have roles
- An instruction is a **structured bit pattern**

## Section summary

- Bits do not carry meaning by themselves
- Meaning comes from structure
- Instructions are structured bit patterns

# Lecture 1a — Fields, Registers, and Operations
<!-- Tree -->

## What do operand fields refer to?

- They refer to **registers**
- Example register names:
  - `R0, R1, R2, ...`

## Registers are state

- Registers store values
- Those stored values are part of the machine state
- Instructions operate on stored values

## Example instruction

- `[ADD | 2 | 1 | 5]`
- Means:
  - read `R1`
  - read `R5`
  - add
  - write result to `R2`

## Instructions encode operations and operands

- The opcode selects the operation
- Other fields select operands
- One instruction tells the machine:
  - **what to do**
  - **what to do it to**

## Assembly language

- Machine-oriented readable form:
  - `ADD R2, R1, R5`
- Assembly is a readable representation of instruction structure

## 1a summary

- Instruction = structured bits
- Fields refer to registers and operations
- Assembly makes this readable

# Lecture 1b — What Does an Instruction Do?
<!-- Tree -->

## Instructions change state

- Example:
  - `R1 = 5`
  - `R2 = 7`
  - `ADD R3, R1, R2`
  - then `R3 = 12`
- Instructions modify register values

## What is state?

- For now:
  - state = all register values
- Later:
  - we will extend this

## Locality

- An instruction usually changes only part of the state
- Most of the state stays the same

## A register at two levels

- RTL view:
  - a register is a storage element
- Architecture view:
  - `R0, R1, ...` are entries in indexed storage

## Register file: architectural view

- A register file is:
  - a collection of registers
  - plus logic to select which register to read or write

```mermaid
flowchart LR
    A[register numbers] --> B[register file]
    B --> C[selected register values]
```

## Instruction as transformation

- An instruction maps:
  - `state -> state'`
- It transforms the current state into a new state

## Instruction as function

- We can write:
  - `f_instruction(state) = new state`
- This is the mathematical view we will use a lot

## Bits select behaviour

- Example:
  - `[ADD | 3 | 1 | 2]`
- The bits tell the machine to:
  - choose ADD
  - read `R1` and `R2`
  - write `R3`

## From fields to behaviour

- Opcode selects the function
- Operand fields select the data sources and destination
- Structured bits determine behaviour

## Why this matters

- A computer is not magic
- It behaves as it does because bit fields select operations on stored state

## 1b summary

- State = stored register values
- Instructions transform state
- Instruction bits select behaviour
- We can think of an instruction as a function on state

# Lecture 1 — Closing
<!-- Tree -->

## Where we are now

- We know what an instruction is made of
- We know what an instruction does
- We have a first abstract model:
  - `state' = f_instruction(state)`

## Next lecture

- How can one machine implement many instructions?
- How do instruction fields control shared hardware?
