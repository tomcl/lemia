---
title: DECA Part 2 - Computer Architecture
subtitle: Lecture 3 - Inside the Datapath
author: Thomas Clarke
footer: DECA2 Lecture 3
---



## Where we are

%% tree

Two lectures in:

* An instruction is a structured bit pattern; fields drive control signals
* $\text{state}' = f_\iota(\text{state})$ — one instruction, one cycle, one transformation
* The ISA is a contract: encoding $\text{enc}_\iota$ and semantics $f_\iota$
* We used the ALU and register file through their **interfaces**

This week: we open the datapath. Same content, one level deeper.


## Recap: the execution model

```mermaid
graph LR
    RQ["Registers (current state)"] --> F["Combinational logic"]
    F --> RD["Registers (next state)"]
    RD --> |"clock edge"| RQ
```

---

* Registers = state
* Combinational logic = compute next state
* 1 instruction = 1 cycle

This is the RTL pattern. We are about to look inside the combinational block.

## The datapath

%% colwidth=45

```mermaid
graph LR
    RF["Register File"] --> |"data A"| ALU["ALU"]
    RF --> |"data B"| ALU
    ALU --> |"result"| RF
```

---

The combinational block has structure:

* read two registers from RF
* compute a function in ALU
* write the result back to RF

This is the **datapath**.

Data flows through hardware each cycle.

## What the instruction does to the datapath

%% tree

For an instruction to execute, three choices must be made:

* which registers to **read** (inputs)
* which **function** to compute
* which register to **write** (destination)

The instruction word makes all three choices via its fields. Each field controls a different part of the datapath.

The datapath does the same thing every cycle. The instruction picks *which* same thing.

## ALU = function


```mermaid
graph LR
    A["A"] --> ALU
    B["B"] --> ALU
    CTRL["control"] --> ALU
    ALU --> OUT["result"]
```

---

$\text{OUT} = f(A, B, \text{control})$

Combinational. The result depends only on the current inputs. No state inside the ALU.

The control input picks which $f$ runs — exactly like the MUX in L2 picked between ×13 and ×7.

## Operation classes

%% colwidth=55

Most ALUs offer three families of function:

* **Arithmetic** — ADD, SUB
* **Logical** — AND, OR, XOR, NOT
* **Shift** — left, right (logical and arithmetic)

The control input selects one. The interface is fixed; the menu of operations varies between architectures.

---

| control | operation | result |
|---------|-----------|--------|
| 000 | ADD | A + B |
| 001 | SUB | A − B |
| 010 | AND | A AND B |
| 011 | OR | A OR B |

Same A and B going in. Different control → different result.

## When the result doesn't fit

Our registers are 16 bits.

Add two 16-bit values. The result can need 17 bits:
@@0.5
```text
A:        1111 1111 1111 1111
B:      + 0000 0000 0000 0001
result: 1 0000 0000 0000 0000
        ^
        |
       extra bit
```
@@0.5

The low 16 bits go to the destination register. The extra bit has nowhere to go — unless we provide somewhere.

## FlagC: a 1-bit register

%% colwidth=40

```mermaid
graph LR
    A["A"] --> ALU
    B["B"] --> ALU
    CTRL["control"] --> ALU
    ALU --> OUT["low 16 bits → RF"]
    ALU --> FC["extra bit → FlagC"]
```

---

Add a 1-bit register to the datapath. Call it **FlagC**.

**Some ALU operations produce a result one bit wider; the extra bit is stored in FlagC.**

FlagC persists across cycles. It is part of the programmer-visible state, like the registers.

> *There is a second story about FlagC that arrives with the control path in L4. For now: it is data.*

## Part 3a summary

%% tree

* The datapath is RF → ALU → RF, executed every cycle
* The ALU is a combinational function $f(A, B, \text{control})$
* Some operations produce a 17-bit result on 16-bit inputs
* FlagC is a 1-bit register that captures the extra bit
* FlagC is **state** — written by some instructions, readable by later ones

# Part 3b — ADD/SUB inside the ALU

## One adder, two operations

%% tree

The ALU must compute both ADD and SUB. We could build two circuits — but subtraction is just addition with one input negated.

In two's complement:

$$-B = \overline{B} + 1$$

So:

$$A - B = A + \overline{B} + 1$$

We need a way to invert B and a way to add 1. Both are easy.

## Control signals: INVERT and CARRYIN

Two control signals — derived from the opcode — produce two operations from one circuit.

```mermaid
graph LR
    A["A"] --> ADDER
    B["B"] --> XORB["XOR"]
    XORB --> ADDER["Adder"]
    INV["INVERT"] --> XORB
    CIN["CARRYIN"] --> ADDER
    ADDER --> OUT["result"]
    ADDER --> COUT["carry-out"]
```


---

| operation | INVERT | CARRYIN |
|-----------|--------|---------|
| ADD | 0 | 0 |
| SUB | 1 | 1 |



## Output and FlagC

%% colwidth=40

The adder is 17 bits wide internally:

* low 16 bits → register file (write data)
* carry-out → FlagC

For ADD, FlagC tells you whether the addition overflowed the 16-bit range.

For SUB, the wiring is identical: extra bit → FlagC.

Same hardware, same routing. The opcode just changes INVERT and CARRYIN.

---

```mermaid
graph LR
    INSTR["opcode"] --> INV["INVERT"]
    INSTR --> CIN["CARRYIN"]
    INV --> ADDER["17-bit adder"]
    CIN --> ADDER
    A --> ADDER
    B --> ADDER
    ADDER --> |"bits 0-15"| RF["RF write"]
    ADDER --> |"bit 16"| FC["FlagC"]
```

# Mid-slot break

## Mentimeter 1

%% tree

`ADD R3, R1, R2` is executed twice with different register values:

* First: R1 = 0x0001, R2 = 0x0002 → FlagC after = ?
* Second: R1 = 0xFFFF, R2 = 0x0001 → FlagC after = ?

Why are they different? What is FlagC telling you?

Think first.

# Part 3c — Bits with multiple roles

%% tree

## Register-only is limiting

So far every instruction has the form:

```text
OP rc, ra, rb
```

All three operands are register names. To compute `R3 := R1 + 5`, we would have to:

1. put 5 into a register first
2. then add

Two instructions for what should be one.

## Immediate operands

%% colwidth=28  tablefontsize=14 table1col3=20 table1col1=30

A new instruction shape:


`ADD R3, R1, #5`


The last operand is a **literal value**, not a register name.

The bits in the rb position now carry a value, not a register address.

---

| | bits | meaning |
|--|------|---------|
| `ADD R3, R1, R2` | `[ADD\|011\|001\|010]` | rb = R2 (address) |
| `ADD R3, R1, #5` | `[ADDI\|011\|001\|00000101]` | rb = 5 (value) |

The same wires now carry different kinds of information depending on the instruction.

## We can't assume one bit goes to one wire

%% tree

Up to now we could imagine each instruction bit driving a fixed control line:

* opcode bits → ALU control
* rb bits → RF read port B address

That breaks here. The rb bits can no longer go *only* to the register file — sometimes they go to the ALU's B input directly.

We need a block that looks at the instruction and decides where the bits go.

## Decode


```mermaid
graph LR
    INSTR["Instruction word"] --> DECODE["Decode"]
    DECODE --> ALU_CTRL["ALU control"]
    DECODE --> RF_ADDRS["RF read/write addresses"]
    DECODE --> MUX_SEL["operand source select"]
    DECODE --> IMMED["immediate value (extracted)"]
```

---

The **decode** block translates instruction bits into control signals for the rest of the datapath.

It is the answer to: *given that the same bits mean different things in different instructions, who decides?*

Decode is what makes mode-dependent field meanings possible.

> *L2 distinguished two steps: field boundaries (fixed by wiring) and field interpretation (depending on destination). Decode is what step 2 actually looks like as hardware — and the reason EEP1 uses decoded encoding rather than direct opcode-to-control wiring.*

## The operand mux

%% colwidth=50

```mermaid
graph LR
    RF["RF data B"] --> MUX
    IMM["immediate"] --> MUX
    SEL["operand source select"] --> MUX
    MUX --> B["ALU B input"]
```

---

To support both register and immediate operands, the ALU's B input needs a multiplexer:

* **register-mode**: select = 0, ALU sees register data
* **immediate-mode**: select = 1, ALU sees the immediate

Decode produces the select signal from the opcode.

## Truncation

When ADD overflows, the destination register receives the low 16 bits. The 17th bit goes to FlagC.

Equivalently: the value written to the register is the result modulo $2^{16}$.

This is a property of the datapath, not a flaw. All arithmetic on 16-bit registers is implicitly modulo $2^{16}$.

## Part 3c summary

%% tree

* Immediate operands carry a **value** in a field that previously carried a register name
* Same bits, different role — decided by the opcode
* This forces a **decode** block: instruction bits → control signals
* And an **operand mux**: chooses between register data and immediate
* Truncation: 16-bit results are modulo $2^{16}$; the carry goes to FlagC

## ADD R3, R1, #5

%% colwidth=55





```mermaid
flowchart TD
    AS["<b>Assembler</b><br/>ADD R3, R1, #5"]
    MC["<b>Machine code</b><br/>opcode | rc | ra | imm"]
    DEC["<b>Decode</b><br/>opcode → ALU=ADD<br/>mux sel = imm"]
    CS["<b>Control signals</b><br/>ALU ctrl, RF addrs<br/>mux sel, imm value"]
    SC["<b>State change</b><br/>R3 := R1 + 5"]
    AS --> MC --> DEC --> CS --> SC
```



---



```mermaid
flowchart TD
    IMEM["Instruction Memory"] --> DECODE_BLK["Decode"]
    DECODE_BLK --> RF["Register File"]
    DECODE_BLK --> MUX["Operand mux"]
    DECODE_BLK --> ALU["ALU"]
    RF --> MUX
    MUX --> ALU
    ALU --> RF
```



## Where each level lives

Each level of the trace **lives in** a different block:

* **Machine code** — sits in instruction memory
* **Decode** — happens in the decode block
* **Control signals** — emerge from decode; drive RF, mux, ALU
* **State change** — the RF write at the clock edge

The L2 trace was a list. With the datapath open, it becomes a map.

# Part 3d — FlagC as dataflow

## ADD writes, ADC reads


`ADD` writes FlagC:

```text
ADD R3, R1, R2     ; R3 := low 16 bits of (R1 + R2)
                   ; FlagC := carry-out
```

`ADC` (ADd with Carry) reads it:

```text
ADC R3, R1, R2     ; R3 := R1 + R2 + FlagC
                   ; FlagC := new carry-out
```

ADC takes three things to add: A, B, and the previous FlagC. The previous FlagC arrives via CARRYIN to the adder we already built. Same hardware; new opcode lets the carry bit in.

## Why this matters

A single instruction handles 16-bit values. A pair of instructions handles 32-bit values:

```text
ADD R0, R0, R2     ; low half:  R0 := R0 + R2; FlagC := carry
ADC R1, R1, R3     ; high half: R1 := R1 + R3 + carry-from-low
```

The first ADD's overflow flows into the second ADC. Together they perform a 32-bit add.

**FlagC is the wire between them — in time rather than in space.**

## Shifts and FlagC

%% colwidth=65 textfontsize=16

A logical left shift moves every bit one position higher. The top bit falls out.

```
LSL R3, R1 ; R3 := R1 << 1
           ; FlagC := old top bit of R1
```

A complementary instruction reads FlagC into the shift:

```text
XSR R3, R1 ; R3 := (FlagC :: R1) >> 1
           ; FlagC := old bottom bit of R1
```

---

The shift-out bit goes *to* FlagC.

The shift-in bit comes *from* FlagC.

FlagC plays both roles: written by one instruction, read by another.

The same dataflow pattern as ADD/ADC, with shifts.

## Multi-word arithmetic

%% tree

The pattern generalises. To add two 64-bit values stored across four 16-bit register pairs:

```text
ADD R4, R0, R8     ; word 0 (lowest)
ADC R5, R1, R9     ; word 1
ADC R6, R2, R10    ; word 2
ADC R7, R3, R11    ; word 3 (highest)
```

FlagC is a one-bit channel that carries information forward through the sequence.

**Each ADC reads what the previous ADD or ADC wrote.**

**FlagC allows information to pass from one instruction to the next.**

## Shift as multiplication

%% tree

A logical left shift by $n$ moves every bit $n$ positions higher.

Numerically: a left shift by $n$ is multiplication by $2^n$.

* LSL by 1 → ×2
* LSL by 2 → ×4
* LSL by 3 → ×8

The ALU's shift function is a multiplication by a power of two.

## A worked example


You've seen this in the lab. Multiplying by 37:

$$37 = 32 + 4 + 1 = 2^5 + 2^2 + 2^0$$

So:
@@0.5
```text
LSL R1, R0, #5     ; R1 := R0 × 32
LSL R2, R0, #2     ; R2 := R0 × 4
ADD R1, R1, R2     ; R1 := R0 × 36
ADD R1, R1, R0     ; R1 := R0 × 37
```
@@0.5

Each instruction is one datapath pass. Results accumulate across cycles.

You've seen this — now you can see *why* it works: shifts are multiplications by powers of two; additions combine them; the datapath executes one such step per cycle.

## Part 3d summary

%% tree

* Some instructions write FlagC (ADD, LSL, ...)
* Some instructions read FlagC (ADC, XSR, ...)
* FlagC lets information flow from one instruction to the next outside the register file
* This enables operations wider than the register width
* Shifts are arithmetic: powers-of-two multiplications composed across cycles
* *A second use of FlagC arrives in L4 with the control path*

# From datapath to control

## What's missing

%% tree

We can execute one instruction:

* the datapath turns one state into the next
* the ALU computes a function of two operands
* decode translates instruction bits into control signals
* FlagC carries information across instructions

But how do we choose the *next* instruction?

The PC has been quietly incrementing. Real programs need:

* conditional execution
* jumps and branches

The hardware that decides where the PC goes next is the **control path**. That's L4.

## Mentimeter 2

%% tree

A datapath-only CPU (no control path beyond PC + 1) can compute any sequence of arithmetic, shifts, and logical operations on register state.

* What couldn't it do?
* Why is the control path needed?

Think first — then we will discuss.
