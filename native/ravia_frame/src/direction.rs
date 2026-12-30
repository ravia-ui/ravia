//! Container text-direction resolution shared by layout, GPU, and software renderers.

use crate::abi_m7a::{NodeLayoutExt, TEXT_DIRECTION_LTR, TEXT_DIRECTION_RTL};

/// Resolves a node's effective container RTL boolean from its optional [`NodeLayoutExt`].
///
/// Explicit `Ltr` forces `false`, explicit `Rtl` forces `true`, while `Inherit` and `Auto`
/// preserve `parent_rtl` for container layout.
#[inline]
#[must_use]
pub const fn resolve_node_rtl(layout_ext: Option<&NodeLayoutExt>, parent_rtl: bool) -> bool {
    match layout_ext {
        Some(ext) => match ext.text_direction() {
            TEXT_DIRECTION_LTR => false,
            TEXT_DIRECTION_RTL => true,
            _ => parent_rtl,
        },
        None => parent_rtl,
    }
}

#[cfg(test)]
mod tests {
    use super::resolve_node_rtl;
    use crate::abi_m7a::{
        NodeLayoutExt, NODE_LAYOUT_FLAG_DIRECTION_AUTO, NODE_LAYOUT_FLAG_DIRECTION_LTR,
        NODE_LAYOUT_FLAG_DIRECTION_RTL,
    };

    #[test]
    fn resolve_node_rtl_honors_explicit_and_inherited_directions() {
        assert!(!resolve_node_rtl(None, false));
        assert!(resolve_node_rtl(None, true));

        let inherit = NodeLayoutExt::default();
        assert!(!resolve_node_rtl(Some(&inherit), false));
        assert!(resolve_node_rtl(Some(&inherit), true));

        let auto = NodeLayoutExt {
            flags: NODE_LAYOUT_FLAG_DIRECTION_AUTO,
            ..NodeLayoutExt::default()
        };
        assert!(!resolve_node_rtl(Some(&auto), false));
        assert!(resolve_node_rtl(Some(&auto), true));

        let ltr = NodeLayoutExt {
            flags: NODE_LAYOUT_FLAG_DIRECTION_LTR,
            ..NodeLayoutExt::default()
        };
        assert!(!resolve_node_rtl(Some(&ltr), false));
        assert!(!resolve_node_rtl(Some(&ltr), true));

        let rtl = NodeLayoutExt {
            flags: NODE_LAYOUT_FLAG_DIRECTION_RTL,
            ..NodeLayoutExt::default()
        };
        assert!(resolve_node_rtl(Some(&rtl), false));
        assert!(resolve_node_rtl(Some(&rtl), true));
    }
}
