---
title: DECA Part 2 - Computer Architecture
subtitle: From Fixed Function to Programmable Machine
author: Thomas Clarke
---

## Where we are

<!-- tree -->

Last week:

* An instruction is a structured bit pattern
* Fields select registers and operations
* $\text{state}' = f_\text{instr}(\text{state})$

In the transition lab:

* You are building circuits that compute by applying a function to stored values each cycle

This week: how do these connect?

## Your transition lab circuit

```mermaid
graph LR
    RQ["R (current state)"] --> F["Combinational logic: ×13"]
    F --> RD["R.D (next state)"]
    RD --> |"clock edge"| RQ
```
---

Every cycle: $R_{\textrm{next}} = f(R_{\textrm{current}})$

The function $f$ is wired in. The hardware *is* the computation.

## What if we want a different function?

<!-- tree -->

Your ×13 circuit computes one function, forever.

What if we wanted the same hardware to compute ×13 *or* ×7, depending on an input signal?

You already know how.

## A MUX selects which function runs

```mermaid
graph LR
    RQ["R"] --> M13["×13"]
    RQ --> M7["×7"]
    M13 --> MUX
    M7 --> MUX
    SEL["select"] --> MUX
    MUX --> RD["R.D"]
    RD --> |"clock"| RQ
```

---

select = 0 → multiply by 13

select = 1 → multiply by 7

Same registers, same clock, same structure. The control input chooses the behaviour.

## A CPU does exactly this

<!-- tree -->

A CPU datapath is a circuit like the one you built:

* Registers store the current state
* Combinational logic computes the next state
* A clock edge captures the result

The difference: the control input that selects the function **is the instruction**.

**The instruction word drives a bundle of control signals.**

## One datapath, many instructions

Three instructions, one machine:

```text
ADD R3, R1, R2    →  R3 := R1 + R2
SUB R3, R1, R2    →  R3 := R1 − R2
AND R3, R1, R2    →  R3 := R1 AND R2
```

Same registers read. Same register written. Different operation.

What changed? Only the opcode — one field of the instruction.

## The ALU: one block, many operations

```mermaid
graph LR
    A["A (from register file)"] --> ALU
    B["B (from register file)"] --> ALU
    CTRL["control (from opcode)"] --> ALU
    ALU --> OUT["result"]
```
---

$$\text{OUT} = f(A, B, \text{control})$$

* control = 00 → ADD
* control = 01 → SUB
* control = 10 → AND

The ALU is the MUX-selecting function block at the heart of the datapath.

## Fields drive the rest of the machine

```text
[ADD | 3 | 1 | 2]
```
@@1
* opcode → ALU control: selects ADD
* ra (= 1) → register file read port A: reads R1
* rb (= 2) → register file read port B: reads R2
* rc (= 3) → register file write address: writes R3
@@1
**Each field is a control signal. Each drives a different part of the datapath.**

## The datapath

<!-- colwidth=60 -->

```mermaid
graph LR
    INSTR["Instruction word"] --> |"opcode"| ALU_CTRL["ALU control"]
    INSTR --> |"ra"| RF_RA["RF read addr A"]
    INSTR --> |"rb"| RF_RB["RF read addr B"]
    INSTR --> |"rc"| RF_WR["RF write addr"]
    RF["Register File"] --> |"data A"| ALU["ALU"]
    RF --> |"data B"| ALU
    ALU_CTRL --> ALU
    ALU --> |"result"| RF
```

---

The datapath implements: 

$\text{state}' = f_\text{instr}(\text{state})$
@@0.5
* Register file supplies state (via ra, rb)
* ALU computes the function (selected by opcode)
* Result writes back (to rc)

## Tracing one instruction: assembler to state change


| Level | Content |
|-------|---------|
| **Assembler** | `ADD R3, R1, R2` |
| **Machine word** | `[ADD | 3 | 1 | 2]` — bits split into fields |
| **Control signals** | opcode → ALU:ADD, ra → read R1, rb → read R2, rc → write R3 |
| **State change** | R1=5, R2=7 → ALU computes 12 → R3 := 12 |

---

**Four levels of description. Same instruction. Each level answers a different question.**

## Tracing again: SUB

| Level | Content |
|-------|---------|
| **Assembler** | `SUB R3, R1, R2` |
| **Machine word** | `[SUB | 3 | 1 | 2]` |
| **Control signals** | opcode → ALU:SUB, ra → read R1, rb → read R2, rc → write R3 |
| **State change** | R1=5, R2=7 → ALU computes −2 → R3 := −2 |

---

Compare with the previous slide. What changed?

Only the opcode → only the ALU control line → only the operation.

Everything else — register reads, write address, data flow — identical.

## Part 2a summary

<!-- tree -->

* The transition lab pattern is the CPU pattern: registers → function → registers
* In a CPU, the instruction word selects which function runs
* Each instruction field is a control signal driving a different part of the datapath
* The datapath implements state' = f_instr(state)

# Mid-slot break

## Mentimeter 1

<!-- tree -->

`[ADD | 3 | 1 | 2]` and `[SUB | 3 | 1 | 2]` use identical register fields.

* In the hardware, what is different between executing one and the other?
* What is identical?

Think first — then we will discuss.

# Part 2b — Execution Over Time

## One instruction done. Now what?

<!-- tree -->

We can execute one instruction: one cycle, one state transformation.

Now: how does a sequence of instructions execute?

Two things are needed:

* somewhere to store the instructions
* something to select the next one

## Instruction memory

Instructions are stored in a separate memory.

Each location holds one instruction. Each location has an address.

For EEP1: instruction memory is read-only during execution. The program is loaded before the machine runs.

## The Program Counter

```mermaid
graph LR
    PC["PC (register)"] --> |"address"| IMEM["Instruction Memory"]
    IMEM --> |"instruction"| DATAPATH["Datapath"]
    PC --> ADD1["+1"]
    ADD1 --> |"next address"| PC
```

The Program Counter is a register that holds the address of the current instruction.

Each cycle it increments: $PC_\text{next} = PC + 1$

That is all it does — for now.

## The execution cycle

```mermaid
graph LR
    F["Fetch: PC → instruction memory → instruction"] --> D["Decode: split instruction into fields"]
    D --> E["Execute: fields configure datapath, ALU computes"]
    E --> U["Update: result → register file, PC → PC+1"]
    U --> F
```

Every cycle, the same sequence:

**Fetch → Decode → Execute → Update → repeat**

One pass = one instruction = one cycle.

## Tracing a program: the setup

Initial state: R0 = 3, R1 = 5, R2 = 4, R3 = 0

Program (starting at address 0):

```text
0: ADD R3, R0, R1
1: SUB R1, R2, R3
2: ADD R2, R1, R0
```

We will trace this cycle by cycle, across all four levels.

## Cycle 1: ADD R3, R0, R1

| | Detail |
|---|---|
| **PC** | 0 |
| **Fetched instruction** | `[ADD | 3 | 0 | 1]` |
| **Control signals** | ALU: ADD, read R0 and R1, write R3 |
| **Computation** | 3 + 5 = 8 |
| **State after** | R0=3, R1=5, R2=4, **R3=8**, PC=1 |

## Cycle 2: SUB R1, R2, R3

| | Detail |
|---|---|
| **PC** | 1 |
| **Fetched instruction** | `[SUB | 1 | 2 | 3]` |
| **Control signals** | ALU: SUB, read R2 and R3, write R1 |
| **Computation** | 4 − 8 = −4 |
| **State after** | R0=3, **R1=−4**, R2=4, R3=8, PC=2 |

Notice: R3 was written last cycle. This cycle, we read the new value.

The output of each instruction is available as input to the next.

## Cycle 3: ADD R2, R1, R0

| | Detail |
|---|---|
| **PC** | 2 |
| **Fetched instruction** | `[ADD\| 2 | 1 | 0]` |
| **Control signals** | ALU: ADD, read R1 and R0, write R2 |
| **Computation** | −4 + 3 = −1 |
| **State after** | R0=3, R1=−4, **R2=−1**, R3=8, PC=3 |

## What we just did

<!-- tree -->

We traced three instructions through the machine. At each cycle we knew:

* which instruction was fetched (from the PC)
* how its fields configured the datapath
* what the ALU computed
* how the state changed

We did **not** need to know:

* how the ALU performs addition internally
* how instruction memory is built
* how the register file selects between registers

We used their interfaces.

## The ISA is the contract

<!-- tree -->

What we traced is completely described by:

* the set of instructions and their formats
* the effect of each instruction on state
* the rule that PC increments each cycle

This is the **Instruction Set Architecture** — the ISA.

The programmer writes to it. The hardware implements it. Neither needs to know the other's details.

## Above and below the ISA

```mermaid
graph TB
    SW["Above the ISA: assembler, compilers, OS"] --> ISA["ISA: the contract"]
    ISA --> HW["Below the ISA: datapath, control, memory, timing"]
```

Everything above the ISA sees instructions and state.

Everything below the ISA sees gates, wires, and clock edges.

Next week (L3): we go below the ISA and look inside the datapath.

## Part 2b summary


<!-- tree treewidth=25 -->
* The PC sequences through instruction memory: $PC_\text{next} = PC + 1$
* Each cycle: *Fetch → Decode → Execute → Update*
* One cycle = one instruction = one state transformation
* A program is a sequence of transformations: $\text{state}_{n+1} = f_\text{instr}[n](\text{state}_n)$
* You can trace execution across levels using component interfaces, without knowing every internal detail

## Mentimeter 2

<!-- tree -->

Two completely different hardware designs run the same program and produce the same final register values.

* What must they agree on?
* What are they free to do differently?

Think first — then we will discuss.
