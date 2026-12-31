using CompMs.App.Msdial.Utility.Tests;
using CompMs.Graphics.Behavior;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace CompMs.App.Msdial.View.Search.Tests;

/// <summary>
/// The m/z and retention time boxes of the peak tables apply a typed value on Enter, not only when the box loses focus.
/// </summary>
[TestClass]
public class TextBoxCommitOnEnterBehaviorTests
{
    private sealed class Source : INotifyPropertyChanged
    {
        private double _value;
        public double Value {
            get => _value;
            set {
                _value = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    // A box bound as the range slider's boxes are: the default trigger for Text, so the source is updated on leaving the box.
    private static void WithBox(bool enabled, System.Action<TextBox, Source> test) {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            var source = new Source { Value = 1d, };
            var box = new TextBox { DataContext = source, };
            box.SetBinding(TextBox.TextProperty, new Binding(nameof(Source.Value)) { StringFormat = "F4", });
            TextBoxCommitOnEnterBehavior.SetIsEnabled(box, enabled);
            var window = new Window { Content = box, Width = 200, Height = 80, ShowActivated = false, ShowInTaskbar = false, };
            window.Show();
            try {
                test(box, source);
            }
            finally {
                window.Close();
            }
        });
    }

    private static KeyEventArgs Press(TextBox box, Key key) {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box), 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent, };
        box.RaiseEvent(args);
        return args;
    }

    [TestMethod]
    public void EnterAppliesTheTypedValue() {
        WithBox(enabled: true, (box, source) => {
            box.Text = "250.5";
            Assert.AreEqual(1d, source.Value);

            var args = Press(box, Key.Enter);

            Assert.AreEqual(250.5d, source.Value);
            Assert.IsTrue(args.Handled);
        });
    }

    [TestMethod]
    public void OtherKeysLeaveTheValueToBeAppliedLater() {
        WithBox(enabled: true, (box, source) => {
            box.Text = "250.5";

            var args = Press(box, Key.Tab);

            Assert.AreEqual(1d, source.Value);
            Assert.IsFalse(args.Handled);
        });
    }

    [TestMethod]
    public void WithoutTheBehaviorEnterDoesNotApplyTheValue() {
        WithBox(enabled: false, (box, source) => {
            box.Text = "250.5";

            Press(box, Key.Enter);

            Assert.AreEqual(1d, source.Value);
        });
    }
}
