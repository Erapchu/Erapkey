fn main() {
    // "fluent" follows the colour scheme chosen at run time (Palette.color-scheme),
    // so the std widgets (ListView, LineEdit, ScrollView) switch with the app theme.
    let config = slint_build::CompilerConfiguration::new().with_style("fluent".into());
    slint_build::compile_with_config("ui/app.slint", config).expect("Slint UI failed to compile");
}
