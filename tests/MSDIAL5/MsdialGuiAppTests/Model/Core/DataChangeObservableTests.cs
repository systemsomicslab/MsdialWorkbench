using CompMs.CommonMVVM;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.ObjectModel;

namespace CompMs.App.Msdial.Model.Core.Tests
{
    [TestClass()]
    public class DataChangeObservableTests
    {
        [TestMethod()]
        public void TicksForAChangedAddedOrRemovedElement() {
            var first = new Spot();
            var items = new ObservableCollection<Spot> { first, };
            var ticks = 0;
            using var subscription = System.ObservableExtensions.Subscribe(DataChangeObservable.OfElements(new ReadOnlyObservableCollection<Spot>(items)), _ => ticks++);

            first.Comment = "checked";
            Assert.AreEqual(1, ticks);

            var added = new Spot();
            items.Add(added);
            Assert.AreEqual(2, ticks);
            added.Comment = "added";
            Assert.AreEqual(3, ticks, "An element added later is watched as well.");

            items.Remove(first);
            Assert.AreEqual(4, ticks);
            first.Comment = "removed";
            Assert.AreEqual(4, ticks, "A removed element is no longer watched.");
        }

        sealed class Spot : BindableBase
        {
            public string Comment {
                get => _comment;
                set => SetProperty(ref _comment, value);
            }
            private string _comment = string.Empty;
        }
    }
}
