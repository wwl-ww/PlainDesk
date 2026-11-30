fn main() {
    slint_build::compile_with_config(
        "ui/desktop.slint",
        slint_build::CompilerConfiguration::new().with_style("fluent-dark".into()),
    )
    .expect("compile the PlainDesk Slint components");
}
