//! Spectral bands are stored in zigzag order until inverse transformation.
use super::{
    image::{Result, BAD},
    jpeg_entropy::{Bits, Table},
    jpeg_markers::Scan,
};

fn correct(bits: &mut Bits, coef: &mut i32, step: i32) -> Result<()> {
    if *coef != 0 && bits.read(1)? != 0 && coef.abs() & step == 0 {
        *coef += coef.signum() * step;
        if coef.abs() > 1023 {
            return Err(BAD);
        }
    }
    Ok(())
}

pub(super) fn ac(
    bits: &mut Bits,
    table: Table,
    scan: Scan,
    block: &mut [i32],
    eob: &mut usize,
) -> Result<()> {
    let refine = scan.hi != 0;
    let step = 1 << scan.lo;
    let mut k = scan.start.max(1);
    while k <= scan.end && *eob == 0 {
        let token = bits.symbol(table)?;
        let n = token & 15;
        let mut zeros = token >> 4;
        if n == 0 && zeros != 15 {
            if scan.start == 0 && zeros != 0 {
                return Err(BAD);
            }
            *eob = (1 << zeros) + bits.read(zeros)? as usize;
            break;
        }
        let value = if n == 0 {
            zeros = 16;
            0
        } else if refine {
            if n != 1 || step > 1023 {
                return Err(BAD);
            }
            if bits.read(1)? == 1 {
                step
            } else {
                -step
            }
        } else {
            // The run contains only zeros in the first transmission.
            let value = bits.signed(n)? * step;
            if value.abs() > 1023 {
                return Err(BAD);
            }
            value
        };
        while zeros != 0 || value != 0 && k <= scan.end && block[k] != 0 {
            if k > scan.end {
                return Err(BAD);
            }
            if block[k] == 0 {
                zeros -= 1;
            } else if refine {
                correct(bits, &mut block[k], step)?;
            } else {
                return Err(BAD);
            }
            k += 1;
        }
        if value != 0 {
            if k > scan.end {
                return Err(BAD);
            }
            block[k] = value;
            k += 1;
        }
    }
    if *eob != 0 {
        if refine {
            for coef in &mut block[k..=scan.end] {
                correct(bits, coef, step)?;
            }
        }
        *eob -= 1;
    }
    Ok(())
}
