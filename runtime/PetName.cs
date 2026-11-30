using System;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

namespace QibaiDesktop
{
    sealed partial class PetWindow
    {
        const int MaxPetNameLength = 32;
        string customPetName;
        bool editingPetName;
        string PetDisplayName { get { return customPetName ?? TextFor("绮白", "Qibai"); } }

        static string CleanPetName(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return null;
            var name = new StringBuilder(MaxPetNameLength);
            var elements = StringInfo.GetTextElementEnumerator(value.Trim());
            while (elements.MoveNext()) {
                string part = elements.GetTextElement();
                if (Char.IsControl(part[0]) || (part.Length == 1 && Char.IsSurrogate(part[0]))) continue;
                if (name.Length + part.Length > MaxPetNameLength) break;
                name.Append(part);
            }
            string trimmed = name.ToString().Trim();
            return trimmed.Length == 0 ? null : trimmed;
        }

        void RefreshPetName()
        {
            string name = PetDisplayName;
            AccessibleName = name + TextFor(" · 桌宠", " · Desktop Pet");
            menu.AccessibleName = name + TextFor("选项", " options");
            toolbar.AccessibleName = name + TextFor(" · 工具条", " · Toolbar");
            response.AccessibleName = name + TextFor(" · 回应", " · Response");
            taskPanel.SetPetName(name, IsEnglish);
            UpdateQuotaTitle(true);
        }

        void RenamePet()
        {
            if (editingPetName) return;
            editingPetName = true;
            try {
                HideHoverControls();
                response.Hide();
                using (var dialog = new Form {
                    Text = TextFor("更改名字", "Rename pet"), FormBorderStyle = FormBorderStyle.FixedDialog,
                    StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, ShowIcon = false,
                    MinimizeBox = false, MaximizeBox = false, Font = SystemFonts.MessageBoxFont,
                    AutoScaleDimensions = new SizeF(96,96), AutoScaleMode = AutoScaleMode.Dpi,
                    ClientSize = new Size(354,117), BackColor = palette.Paper, ForeColor = palette.Text
                }) {
                    string label = TextFor("桌宠名字", "Pet name");
                    var prompt = new Label { Text = label, AutoSize = true, Location = new Point(14,12) };
                    var input = new TextBox { Name = "petNameInput", AccessibleName = label, Text = PetDisplayName,
                        MaxLength = MaxPetNameLength, Location = new Point(14,34), Width = 326, TabIndex = 0 };
                    var reset = new Button { Text = TextFor("恢复默认", "Restore default"), Location = new Point(14,76),
                        Size = new Size(112,28), DialogResult = DialogResult.Retry, TabIndex = 3 };
                    var save = new Button { Text = TextFor("保存", "Save"), Location = new Point(176,76),
                        Size = new Size(78,28), DialogResult = DialogResult.OK, TabIndex = 1 };
                    var cancel = new Button { Text = TextFor("取消", "Cancel"), Location = new Point(262,76),
                        Size = new Size(78,28), DialogResult = DialogResult.Cancel, TabIndex = 2 };
                    foreach (var button in new[]{reset,save,cancel}) {
                        button.UseVisualStyleBackColor = true;
                        button.ForeColor = SystemColors.ControlText;
                    }
                    dialog.Controls.AddRange(new Control[]{prompt,input,reset,save,cancel});
                    dialog.AcceptButton = save;
                    dialog.CancelButton = cancel;
                    dialog.Shown += delegate { input.Focus(); input.SelectAll(); };
                    var result = dialog.ShowDialog(this);
                    if (result != DialogResult.OK && result != DialogResult.Retry) return;
                    string next = result == DialogResult.Retry ? null : CleanPetName(input.Text);
                    if (customPetName == null && next == PetDisplayName) return;
                    if (next == customPetName) return;
                    customPetName = next;
                    RefreshPetName();
                    Save();
                }
            } finally {
                editingPetName = false;
            }
        }
    }
}
