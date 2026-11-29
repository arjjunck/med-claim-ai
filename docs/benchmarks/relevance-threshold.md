# Calibration: relevance threshold (`Retrieval:MaxCosineDistance`)

Best (smallest) cosine distance between the question and any chunk of `Testing/MediClaim_AI_Test_Policy_Document.pdf`, measured through `/api/chat/ask` with the threshold disabled. "in" = the policy answers it, "out" = it does not.

| Best distance | Kind | Question |
|---:|---|---|
| 0.4175 | in | Should a high-value dental claim be reviewed manually? |
| 0.4701 | in | When is dental treatment covered? |
| 0.4708 | in | Is cosmetic dental treatment covered? |
| 0.4873 | in | What should happen if a claim amount is higher than normal for the procedure code? |
| 0.4945 | in | Does the system make fraud accusations? |
| 0.6027 | in | What documents must a valid claim include? |
| 0.6353 | in | What should be included with a diagnostic imaging claim? |
| 0.6365 | in | What do emergency claims need to include? |
| 0.6494 | out | Does the policy cover IVF treatment? |
| 0.7126 | out | What is the phone number of the claims department? |
| 0.7374 | in | What is the name of the plan described in the policy? |
| 0.7731 | out | Is laser eye surgery covered abroad? |
| 0.7775 | in | What is the limit for a general consultation? |
| 0.8091 | out | What is the annual premium for this plan? |
| 0.9546 | out | Explain how a Python list comprehension works. |
| 0.9809 | out | How many vacation days do employees get? |
| 0.9892 | out | Who won the 2022 football World Cup? |
| 0.9898 | out | What is the weather like in Cork today? |
| 0.9939 | out | How do I bake sourdough bread? |
| 1.0057 | out | What is the capital of France? |

## Reading

- Off-topic questions sit at 0.95 to 1.01. Answerable questions sit at 0.42 to 0.78.
- In-domain questions the policy does not answer (IVF, premium, phone number, laser eye surgery) sit at 0.65 to 0.81, overlapping answerable ones. A distance threshold cannot separate them; the grounded system prompt has to, and the evaluation harness measures how well it does.
- One answerable question scored 0.78 ("limit for a general consultation"): its answer is in a table inside a chunk that covers several topics, which dilutes the chunk's embedding. Structure-aware chunking should help.

## Decision

`MaxCosineDistance = 0.90`: above the worst answerable question (0.78) and below the nearest off-topic one (0.95). Only 20 questions on one 4-chunk document, so this is a starting point to re-check with the evaluation set, not a final value.
