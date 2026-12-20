//! Decode each declared MCU exactly once. Restart boundaries are checked before the next MCU.
use super::{
    image::{Result, BAD},
    jpeg_entropy::Bits,
    jpeg_markers::{Frame, Scan, Tables},
    jpeg_progressive,
};

struct State<'a, 'b> {
    bits: Bits<'a>,
    tables: &'b Tables<'a>,
    scan: Scan,
    dc: [i32; 3],
    eob: usize,
}
impl State<'_, '_> {
    fn block(&mut self, c: usize, block: &mut [i32]) -> Result<()> {
        let s = self.scan;
        if s.start == 0 {
            if s.hi == 0 {
                let n = self.bits.symbol(self.tables.dc[s.dc[c]])?;
                let pred = i64::from(self.dc[c]) + i64::from(self.bits.signed(n)?);
                let value = pred << s.lo;
                if !(-1024..=1023).contains(&value) {
                    return Err(BAD);
                }
                self.dc[c] = i32::try_from(pred).map_err(|_| BAD)?;
                block[0] = i32::try_from(value).map_err(|_| BAD)?;
            } else {
                let dc = block[0] | (self.bits.read(1)? << s.lo);
                if !(-1024..=1023).contains(&dc) {
                    return Err(BAD);
                }
                block[0] = dc;
            }
        }
        if s.end > 0 {
            jpeg_progressive::ac(
                &mut self.bits,
                self.tables.ac[s.ac[c]],
                s,
                block,
                &mut self.eob,
            )?;
        }
        Ok(())
    }
}
pub(super) fn read<'a>(
    input: &'a [u8],
    frame: &Frame,
    tables: &Tables<'a>,
    scan: Scan,
    coeff: &mut [i32],
) -> Result<&'a [u8]> {
    let mut state = State {
        bits: Bits::new(input),
        tables,
        scan,
        dc: [0; 3],
        eob: 0,
    };
    let (cols, rows) = if scan.n == 1 {
        let c = frame.comps[scan.ids[0]];
        let first = frame.comps[0];
        (
            (frame.size.w * c.h).div_ceil(8 * first.h),
            (frame.size.h * c.v).div_ceil(8 * first.v),
        )
    } else {
        (frame.x, frame.y)
    };
    let mut rst = 0;
    for m in 0..rows * cols {
        if m != 0 && tables.interval != 0 && m % tables.interval == 0 {
            if state.eob != 0 {
                return Err(BAD);
            }
            state.bits.restart(rst)?;
            rst = (rst + 1) % 8;
            state.dc = [0; 3];
        }
        for &i in &scan.ids[..scan.n] {
            let c = frame.comps[i];
            let (w, h) = if scan.n == 1 { (1, 1) } else { (c.h, c.v) };
            for y in 0..h {
                for x in 0..w {
                    let block =
                        ((m / cols * h + y) * frame.x * c.h + (m % cols * w + x)) * 64 + c.base;
                    state.block(i, &mut coeff[block..block + 64])?;
                }
            }
        }
    }
    if state.eob != 0 {
        return Err(BAD);
    }
    state.bits.align()?;
    Ok(state.bits.rest)
}
