using CommunityToolkit.Mvvm.ComponentModel;
using Erapkey.Core.Models;
using System;
using System.Collections;
using System.ComponentModel;
using System.Diagnostics;

namespace Erapkey.App.ViewModels
{
    /// <summary>
    /// A field of an entry. <see cref="ValidateValue"/> reports an empty value through <see cref="INotifyDataErrorInfo"/>;
    /// the error stays until the next validation.
    /// </summary>
    [DebuggerDisplay("{Model}")]
    public class PassFieldViewModel : ObservableObject, INotifyDataErrorInfo
    {
        private const string EmptyValueError = "Field shouldn't be empty.";

        private string _valueError;

        public PassField Model { get; }

        public string Name
        {
            get => Model.Name;
            set
            {
                if (Model.Name == value)
                    return;

                Model.Name = value;
                OnPropertyChanged();
            }
        }

        public string Value
        {
            get => Model.Value;
            set
            {
                if (Model.Value == value)
                    return;

                Model.Value = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasText));
            }
        }

        public bool HasText => !string.IsNullOrWhiteSpace(Value);

        public bool HasErrors => _valueError is not null;

        public event EventHandler<DataErrorsChangedEventArgs> ErrorsChanged;

        public PassFieldViewModel(PassField field)
        {
            Model = field ?? throw new ArgumentNullException(nameof(field));
        }

        /// <summary>A value that is empty or only white space is an error.</summary>
        public void ValidateValue()
        {
            var error = string.IsNullOrWhiteSpace(Value) ? EmptyValueError : null;
            if (error == _valueError)
                return;

            _valueError = error;
            ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(nameof(Value)));
            OnPropertyChanged(nameof(HasErrors));
        }

        public IEnumerable GetErrors(string propertyName) =>
            _valueError is not null && (string.IsNullOrEmpty(propertyName) || propertyName == nameof(Value))
                ? new[] { _valueError }
                : Array.Empty<string>();
    }
}
