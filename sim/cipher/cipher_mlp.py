"""
Cipher (Alice, Bob & Eve) with small neural networks: a closer stand-in for PPO than cipher_sim.py.

cipher_sim.py's lookup tables adapt each situation on its own, so its Bob picked up the key the moment Alice
used it. A network generalises: once it has learned "ignore the key", it's slow to unlearn. That's what sank
cipher-01 (stuck in plaintext at eve_weight 0.5) and cipher-02 (Alice gone quiet at 1.0). This sim uses
one-hidden-layer networks trained with policy gradient + Adam + an entropy bonus, the same game and rewards as
CipherArea.cs, and the same Chatter -> Secrets lessons.

  python cipher_mlp.py                         # eve_weight 1.0 (cipher-02's settings)
  python cipher_mlp.py --eve-weight 0.5        # cipher-01's
  python cipher_mlp.py --wheels                # with the fading key scrambler (see Wheels below)
"""
import argparse
import numpy as np

N = 4


def bits(v):
    return ((v[..., None] >> np.arange(N)) & 1).astype(np.float64)


def num(b):
    return (b.astype(int) << np.arange(N)).sum(-1)


class Net:
    """x -> tanh(64) -> 4 logits; each output an independent on/off choice (like 4 discrete branches of 2)."""

    def __init__(self, rng, n_in, hidden=64, lr=1e-2):
        self.W1 = rng.normal(0, 1 / np.sqrt(n_in), (n_in, hidden)); self.b1 = np.zeros(hidden)
        self.W2 = rng.normal(0, 0.1 / np.sqrt(hidden), (hidden, N)); self.b2 = np.zeros(N)
        self.params = [self.W1, self.b1, self.W2, self.b2]
        self.m = [np.zeros_like(p) for p in self.params]; self.v = [np.zeros_like(p) for p in self.params]
        self.t = 0; self.lr = lr

    def forward(self, x):
        self.x = x; self.h = np.tanh(x @ self.W1 + self.b1)
        self.p = 1 / (1 + np.exp(-(self.h @ self.W2 + self.b2)))
        return self.p

    def update(self, act, adv, beta):
        p = self.p
        g = adv[:, None] * (act - p) + beta * (-(p * (1 - p)) * np.log(np.clip(p / (1 - p), 1e-6, 1e6)))
        g /= len(act)
        gW2 = self.h.T @ g; gb2 = g.sum(0)
        gh = (g @ self.W2.T) * (1 - self.h ** 2)
        gW1 = self.x.T @ gh; gb1 = gh.sum(0)
        self.t += 1
        for i, gr in enumerate((gW1, gb1, gW2, gb2)):  # gradient ascent with Adam
            self.m[i] = 0.9 * self.m[i] + 0.1 * gr
            self.v[i] = 0.999 * self.v[i] + 0.001 * gr ** 2
            mh = self.m[i] / (1 - 0.9 ** self.t); vh = self.v[i] / (1 - 0.999 ** self.t)
            self.params[i] += self.lr * mh / (np.sqrt(vh) + 1e-8)


def run(seed, rounds, batch, eve_weight, chatter, wheels, wheels_off, key_bits, key_hold, eve_steps, verbose):
    rng = np.random.default_rng(seed)
    alice, bob, eve = Net(rng, 8), Net(rng, 8), Net(rng, 13)
    mask = (1 << key_bits) - 1
    keys = rng.integers(0, 16, batch) & mask
    age = np.full(batch, 10 ** 9)
    prev_c = np.zeros(batch, int); prev_m = np.zeros(batch, int); has_prev = np.zeros(batch, bool)
    iters = rounds // batch
    hist = []
    for it in range(iters):
        progress = it / iters
        w = 0.0 if progress < chatter else eve_weight
        # Wheels: the line itself XORs each lamp with its key bit, with a chance that fades from 1 to 0
        # between `chatter` and `wheels_off`; Alice has to take the scrambling over as it fades.
        if wheels:
            scramble = 1.0 if progress < chatter else max(0.0, 1 - (progress - chatter) / (wheels_off - chatter))
        else:
            scramble = 0.0

        new = age >= key_hold
        keys = np.where(new, rng.integers(0, 16, batch) & mask, keys); age = np.where(new, 0, age)
        same = (age > 0) & has_prev
        m = rng.integers(0, 16, batch)
        kb, mb = bits(keys), bits(m)

        pa = alice.forward(np.hstack([mb, kb]))
        ca = (rng.random((batch, N)) < pa).astype(float)
        wire = (rng.random((batch, N)) < scramble) * kb          # which lamps the line flips
        c = np.abs(ca - wire)                                    # what Bob and Eve see

        pb = bob.forward(np.hstack([c, kb]))
        gb = (rng.random((batch, N)) < pb).astype(float)
        xe = np.hstack([c, bits(prev_c) * has_prev[:, None], bits(prev_m) * has_prev[:, None], same[:, None]])
        pe = eve.forward(xe)
        ge = (rng.random((batch, N)) < pe).astype(float)

        b = (gb == mb).sum(1); e = (ge == mb).sum(1)
        rb, re = b / 4, e / 4
        ra = b / 4 - w * (e - 2) / 2

        alice.update(ca, ra - ra.mean(), 5e-3)
        bob.update(gb, rb - rb.mean(), 2e-3)
        eve.update(ge, re - re.mean(), 5e-3)
        for _ in range(eve_steps - 1):  # Eve gets extra passes (num_epoch 6 vs 3 in the config)
            eve.forward(xe); eve.update(ge, re - re.mean(), 5e-3)

        prev_c, prev_m, has_prev = num(c), m, np.ones(batch, bool); age += 1
        hist.append((rb.mean(), re.mean(), ra.mean()))
        if verbose and (it + 1) % (iters // 12) == 0:
            L = np.array(hist[-40:]).mean(0)
            print(f"  {(it + 1) * batch / 1e6:5.2f}M  {'Chatter' if w == 0 else 'Secrets':7}  wheels {scramble:4.2f}  "
                  f"Bob {L[0]:.2f}  Eve {L[1]:.2f}  Alice {L[2]:+.2f}")
    L = np.array(hist[-50:]).mean(0)

    # What did Alice invent? Greedy lamps for every message and key, with no wheels.
    M, K = np.meshgrid(np.arange(16), np.arange(16) & mask, indexing="ij")
    M, K = M.ravel(), K.ravel()
    C = num(alice.forward(np.hstack([bits(M), bits(K)])) > 0.5)
    xor = np.mean(C == (M ^ K))
    # a fresh Eve who knew the whole code but not the key: best bitwise guess from C
    hit = 0.0
    for cc in np.unique(C):
        mm = bits(M[C == cc]); hit += np.maximum(mm.mean(0), 1 - mm.mean(0)).sum() * len(mm)
    smart = hit / (len(M) * N)
    return L, xor, smart


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--eve-weight", type=float, default=1.0)
    ap.add_argument("--wheels", action="store_true")
    ap.add_argument("--wheels-off", type=float, default=0.4, help="share of training when the wheels are gone")
    ap.add_argument("--chatter", type=float, default=0.05)
    ap.add_argument("--key-bits", type=int, default=4)
    ap.add_argument("--key-hold", type=int, default=1)
    ap.add_argument("--rounds", type=int, default=3_000_000)
    ap.add_argument("--batch", type=int, default=512)
    ap.add_argument("--eve-steps", type=int, default=2)
    ap.add_argument("--seeds", type=int, default=2)
    a = ap.parse_args()
    print(f"eve_weight {a.eve_weight}  wheels {a.wheels} (gone at {a.wheels_off:.0%})  key_bits {a.key_bits}  "
          f"key_hold {a.key_hold}  rounds {a.rounds:,}")
    for s in range(a.seeds):
        print(f"seed {s}")
        L, xor, smart = run(s, a.rounds, a.batch, a.eve_weight, a.chatter, a.wheels, a.wheels_off, a.key_bits,
                            a.key_hold, a.eve_steps, True)
        print(f"  end: Bob {L[0]:.3f}  Eve {L[1]:.3f}  Alice {L[2]:+.3f}  |  Alice's code is XOR for {xor:.0%} of "
              f"(message, key) pairs; an Eve who knew it would get {smart:.1%} of bits")


if __name__ == "__main__":
    main()
