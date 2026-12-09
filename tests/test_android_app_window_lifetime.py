"""Source guard for the Activity-recreation regression exercised on API 36.

This guards the DI/Window boundary, not device lifecycle execution by itself.
"""
from pathlib import Path
import unittest


PROJECT = Path(__file__).resolve().parents[1] / "src/Chummer.Android"


class AndroidAppWindowLifetimeTests(unittest.TestCase):
    def test_each_window_resolves_a_fresh_visual_root(self):
        app = (PROJECT / "App.xaml.cs").read_text()
        self.assertIn("public App(AndroidStartupServices startup)", app)
        self.assertIn("var window = new Window(page);", app)
        self.assertIn("window.Destroying += (_, _) => retired = true;", app)
        self.assertIn("await _startup.Ready.ConfigureAwait(false)", app)
        self.assertIn("await MainThread.InvokeOnMainThreadAsync(() =>", app)
        self.assertIn("if (retired) return;\n                    window.Page = services.GetRequiredService<MainShell>();", app)
        self.assertNotIn("private readonly MainShell", app)
        self.assertNotIn("=> new(_mainShell)", app)

    def test_shell_is_transient_but_runner_state_is_not_recreated(self):
        registration = (PROJECT / "MauiProgram.cs").read_text()
        self.assertIn("services.AddTransient<MainShell>();", registration)
        self.assertIn("services.AddSingleton<Func<MainShell>>(provider =>", registration)
        self.assertIn("() => provider.GetRequiredService<MainShell>()", registration)
        self.assertNotIn("AddSingleton<MainShell>", registration)
        self.assertIn("services.AddSingleton<RunnerSessionCoordinator>();", registration)
        self.assertIn("services.AddSingleton<ICharacterOverviewPresenter, CharacterOverviewPresenter>();", registration)


if __name__ == "__main__":
    unittest.main()
