using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using NppPluginNET;
using NppXmlTreeviewPlugin.Parsers;
using NppXmlTreeviewPlugin.Properties;

using Serilog;

namespace NppXmlTreeviewPlugin.Forms
{
    public partial class FormTreeView : Form
    {
        private bool _expanded;
        private bool _workerIsRunning;
        private NppXmlNode _rootNode;
        private readonly ILogger _logger;

        // Tag names hidden from the tree. Replaced as a whole, never modified in place,
        // because the background worker reads it.
        private volatile HashSet<string> _hiddenTags;
        private volatile bool _refreshPending;
        private bool _startCollapsed;
        // Attributes appended to the node labels, for the type of the current document.
        // Null when there is no tree. Replaced as a whole.
        private volatile AttributeProfile _profile;
        private Button _attributeButton;
        private ContextMenuStrip _attributeMenu;
        private Button _filterButton;
        private ContextMenuStrip _filterMenu;
        private ContextMenuStrip _nodeMenu;
        private LabelPainter _labelPainter;

        // The state of the trees already displayed, per file.
        private readonly TreeStateStore _treeStates;
        // The file of the tree on display; null when there is no complete tree to remember.
        private string _displayedPath;
        // The file being parsed.
        private string _parsedPath;

        private const string NameColorKey = "AttributeName";
        private const string ValueColorKey = "AttributeValue";
        private static readonly System.Drawing.Color DefaultNameColor = System.Drawing.Color.FromArgb(178, 34, 34);
        private static readonly System.Drawing.Color DefaultValueColor = System.Drawing.Color.FromArgb(0, 70, 200);
        private const string CommentColorKey = "Comment";
        private static readonly System.Drawing.Color DefaultCommentColor = System.Drawing.Color.FromArgb(0, 128, 0);

        #region CONSTRUCTORS

        public FormTreeView()
        {
            InitializeComponent();

            _logger = new LoggerConfiguration()
                      .WriteTo.RollingFile(@"./plugins/NppXmlTreeviewPlugin/logs/log-{Date}.txt")
                      .CreateLogger();

            this.TooltipButtonToogle.SetToolTip(this.ButtonToggle, "Collapse treeview");

            this._treeStates = TreeStateStore.Load(Main.TreeStateFilePath, _logger);
            // Known once a document is parsed.
            this._hiddenTags = new HashSet<string>(StringComparer.Ordinal);
            this._startCollapsed = Main.LoadStartCollapsed();
            InitializeFilterControls();
            InitializeAttributeControls();
            this._labelPainter = new LabelPainter(this.treeView)
            {
                NameColor = Main.LoadColor(NameColorKey, DefaultNameColor),
                ValueColor = Main.LoadColor(ValueColorKey, DefaultValueColor),
                CommentColor = Main.LoadColor(CommentColorKey, DefaultCommentColor)
            };

            // Get the values from the open document.
            UpdateUserInterface();
        }

        #endregion

        #region PUBLIC METHODS

        /// <summary>
        ///     Updates the plugin user interface.
        /// </summary>
        public void UpdateUserInterface()
        {
            if (this._workerIsRunning)
            {
                // Replayed once the current worker is done.
                this._refreshPending = true;
                return;
            }

            // Start the background worker.
            StartWorker(BackgroundWorker_UpdateUserInterfaceDoWork);
        }


        public void SetNodeSelection()
        {
            if (this._workerIsRunning)
            {
                return;
            }

            StartWorker(BackgroundWorker_SetNodeSelectionDoWork);
        }

        /// <summary>
        ///     Remembers the state of the tree on display, if any, and writes the states to disk.
        /// </summary>
        public void PersistTreeState()
        {
            if (this._displayedPath != null && this.treeView.Nodes.Count > 0)
            {
                var state = TreeState.Capture(this.treeView);
                state.AllExpanded = this._expanded;
                this._treeStates.Set(this._displayedPath, state);
                this._treeStates.Save();
            }
        }

        #endregion

        #region PRIVATE METHODS

        /// <summary>
        ///     Creates the filter button and the context menus.
        /// </summary>
        private void InitializeFilterControls()
        {
            this._filterMenu = new ContextMenuStrip(this.components);
            this._nodeMenu = new ContextMenuStrip(this.components);

            this._filterButton = new Button
            {
                FlatStyle = FlatStyle.Flat,
                Font = new System.Drawing.Font("Microsoft Sans Serif", 6.5F),
                Size = new System.Drawing.Size(60, 18),
                Margin = new Padding(3, 2, 3, 0),
                Padding = new Padding(0)
            };
            this._filterButton.FlatAppearance.BorderSize = 0;
            this._filterButton.Click += FilterButton_Click;
            this.flowLayoutPanel1.Controls.Add(this._filterButton);
            UpdateFilterButtonText();
        }

        private void InitializeAttributeControls()
        {
            this._attributeMenu = new ContextMenuStrip(this.components);
            this._attributeButton = new Button
            {
                FlatStyle = FlatStyle.Flat,
                Font = new System.Drawing.Font("Microsoft Sans Serif", 6.5F),
                Size = new System.Drawing.Size(72, 18),
                Margin = new Padding(3, 2, 3, 0),
                Padding = new Padding(0)
            };
            this._attributeButton.FlatAppearance.BorderSize = 0;
            this._attributeButton.Click += AttributeButton_Click;
            this.flowLayoutPanel1.Controls.Add(this._attributeButton);
            UpdateAttributeButtonText();
        }

        private void UpdateAttributeButtonText()
        {
            var profile = this._profile;
            var count = profile == null ? 0 : profile.Common.Length;
            this._attributeButton.Text = count == 0 ? "Attributs" : $"Attributs ({count})";

            var tip = "Aucun document XML";
            if (profile != null)
            {
                tip = $"Type de XML : {profile.DocumentType}\nCommuns : {Describe(profile.Common)}";
                foreach (var tag in profile.CustomizedTags)
                {
                    tip += $"\n{tag} : {Describe(profile.For(tag))}";
                }
            }
            this.TooltipButtonToogle.SetToolTip(this._attributeButton, tip);
        }

        /// <summary>
        ///     Shows the common list of the current type of document.
        /// </summary>
        private void AttributeButton_Click(object sender, EventArgs e)
        {
            var root = this._rootNode;
            var profile = this._profile;

            this._attributeMenu.Items.Clear();

            if (root == null || profile == null)
            {
                this._attributeMenu.Items.Add(new ToolStripMenuItem("Aucun document XML") { Enabled = false });
            }
            else
            {
                this._attributeMenu.Items.Add(new ToolStripMenuItem(
                    EscapeMenuText($"Attributs communs - {profile.DocumentType}")) { Enabled = false });
                AddAttributeItems(this._attributeMenu.Items, root.CountAttributeNames(), profile.Common,
                    SetCommonAttributes);
            }

            this._attributeMenu.Items.Add(new ToolStripSeparator());
            AddColorItems(this._attributeMenu.Items);

            this._attributeMenu.Show(this._attributeButton, 0, this._attributeButton.Height);
        }

        /// <summary>
        ///     Adds the entries that choose the colours of the labels.
        /// </summary>
        private void AddColorItems(ToolStripItemCollection items)
        {
            var name = new ToolStripMenuItem("Couleur des noms d'attributs...");
            name.Click += (s, a) => ChooseColor(NameColorKey, this._labelPainter.NameColor,
                color => this._labelPainter.NameColor = color);
            items.Add(name);

            var value = new ToolStripMenuItem("Couleur des valeurs...");
            value.Click += (s, a) => ChooseColor(ValueColorKey, this._labelPainter.ValueColor,
                color => this._labelPainter.ValueColor = color);
            items.Add(value);

            var comment = new ToolStripMenuItem("Couleur des commentaires...");
            comment.Click += (s, a) => ChooseColor(CommentColorKey, this._labelPainter.CommentColor,
                color => this._labelPainter.CommentColor = color);
            items.Add(comment);

            var defaults = new ToolStripMenuItem("Couleurs par défaut");
            defaults.Click += (s, a) =>
            {
                Main.SaveColor(NameColorKey, null);
                Main.SaveColor(ValueColorKey, null);
                Main.SaveColor(CommentColorKey, null);
                this._labelPainter.NameColor = DefaultNameColor;
                this._labelPainter.ValueColor = DefaultValueColor;
                this._labelPainter.CommentColor = DefaultCommentColor;
                this.treeView.Invalidate();
            };
            items.Add(defaults);
        }

        private void ChooseColor(string key, System.Drawing.Color current, Action<System.Drawing.Color> apply)
        {
            using (var dialog = new ColorDialog { Color = current, FullOpen = true })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                Main.SaveColor(key, dialog.Color);
                apply(dialog.Color);
                this.treeView.Invalidate();
            }
        }

        /// <summary>
        ///     Creates the sub menu that sets the attributes of one element name.
        /// </summary>
        private ToolStripMenuItem CreateTagAttributeMenu(string tag)
        {
            var root = this._rootNode;
            var profile = this._profile;
            var menu = new ToolStripMenuItem(EscapeMenuText($"Attributs des éléments « {tag} »"));
            if (root == null || profile == null)
            {
                menu.Enabled = false;
                return menu;
            }

            var useCommon = new ToolStripMenuItem("Revenir aux attributs communs")
            {
                Enabled = profile.IsCustomized(tag)
            };
            useCommon.Click += (s, a) => SetTagAttributes(tag, null);
            menu.DropDownItems.Add(useCommon);

            // The first change gives the element name its own list, started from the common one.
            AddAttributeItems(menu.DropDownItems, root.CountAttributeNames(tag), profile.For(tag),
                attributes => SetTagAttributes(tag, attributes));
            return menu;
        }

        /// <summary>
        ///     Adds one checkable entry per attribute name, preceded by an entry that unchecks them all.
        /// </summary>
        private static void AddAttributeItems(ToolStripItemCollection items, SortedDictionary<string, int> counts,
            string[] selected, Action<string[]> apply)
        {
            // Keep the selected attributes listed even when no element carries them.
            foreach (var name in selected)
            {
                if (!counts.ContainsKey(name))
                {
                    counts[name] = 0;
                }
            }

            var clear = new ToolStripMenuItem("Aucun attribut") { Enabled = selected.Length > 0 };
            clear.Click += (s, a) => apply(new string[0]);
            items.Add(clear);
            items.Add(new ToolStripSeparator());

            foreach (var pair in counts)
            {
                var name = pair.Key;
                var item = new ToolStripMenuItem(EscapeMenuText($"{name} ({pair.Value})"))
                {
                    Checked = selected.Contains(name)
                };
                item.Click += (s, a) => apply(selected.Contains(name)
                    ? selected.Where(x => x != name).ToArray()
                    : selected.Concat(new[] { name }).ToArray());
                items.Add(item);
            }
        }

        private void SetCommonAttributes(string[] attributes)
        {
            var profile = this._profile;
            if (profile != null)
            {
                ApplyProfile(profile.WithCommon(attributes));
            }
        }

        private void SetTagAttributes(string tag, string[] attributes)
        {
            var profile = this._profile;
            if (profile != null)
            {
                ApplyProfile(profile.WithTag(tag, attributes));
            }
        }

        private void ApplyProfile(AttributeProfile profile)
        {
            this._profile = profile;
            UpdateAttributeButtonText();

            if (this._workerIsRunning)
            {
                UpdateUserInterface();
                return;
            }

            // Only the labels change: the tree is not rebuilt, so open branches stay open.
            this.treeView.BeginUpdate();
            var pending = new Stack<TreeNode>(this.treeView.Nodes.Cast<TreeNode>());
            while (pending.Count > 0)
            {
                var treeNode = pending.Pop();
                SetLabel(treeNode, (TextBoundary)treeNode.Tag, profile);
                foreach (TreeNode child in treeNode.Nodes)
                {
                    pending.Push(child);
                }
            }
            this.treeView.EndUpdate();
        }

        private void UpdateFilterButtonText()
        {
            var count = this._hiddenTags.Count;
            this._filterButton.Text = count == 0 ? "Filtre" : $"Filtre ({count})";
            var tip = count == 0 ? "Aucun élément masqué" : "Masqués : " + string.Join(", ", this._hiddenTags);
            var root = this._rootNode;
            this.TooltipButtonToogle.SetToolTip(this._filterButton,
                root == null ? "Aucun document XML" : $"Type de XML : {root.TagName}\n{tip}");
        }

        /// <summary>
        ///     Shows one checkable entry per tag name: checked means visible.
        /// </summary>
        private void FilterButton_Click(object sender, EventArgs e)
        {
            var root = this._rootNode;
            var counts = root == null
                ? new SortedDictionary<string, int>(StringComparer.Ordinal)
                : root.CountDescendantTagNames();

            // Keep hidden tags listed even when the current document does not contain them,
            // or when they are only found inside another hidden element.
            foreach (var tag in this._hiddenTags)
            {
                if (!counts.ContainsKey(tag))
                {
                    counts[tag] = 0;
                }
            }

            this._filterMenu.Items.Clear();

            this._filterMenu.Items.Add(new ToolStripMenuItem(EscapeMenuText(
                root == null ? "Aucun document XML" : $"Éléments affichés - {root.TagName}")) { Enabled = false });

            var showAll = new ToolStripMenuItem("Tout afficher") { Enabled = this._hiddenTags.Count > 0 };
            showAll.Click += (s, a) => SetHiddenTags(new HashSet<string>(StringComparer.Ordinal));
            this._filterMenu.Items.Add(showAll);

            var startCollapsed = new ToolStripMenuItem("Ouvrir l'arbre replié") { Checked = this._startCollapsed };
            startCollapsed.Click += (s, a) =>
            {
                this._startCollapsed = !this._startCollapsed;
                Main.SaveStartCollapsed(this._startCollapsed);
                // The new choice applies to every file, the displayed one included.
                this._treeStates.Clear();
                this._treeStates.Save();
                this._displayedPath = null;
                UpdateUserInterface();
            };
            this._filterMenu.Items.Add(startCollapsed);

            var openAtStartup = new ToolStripMenuItem("Ouvrir le panneau au démarrage")
            {
                Checked = Main.LoadOpenAtStartup()
            };
            openAtStartup.Click += (s, a) => Main.SaveOpenAtStartup(!openAtStartup.Checked);
            this._filterMenu.Items.Add(openAtStartup);
            this._filterMenu.Items.Add(new ToolStripSeparator());

            foreach (var pair in counts)
            {
                var tag = pair.Key;
                var item = new ToolStripMenuItem($"{tag} ({pair.Value})")
                {
                    Checked = !this._hiddenTags.Contains(tag)
                };
                item.Click += (s, a) => ToggleTag(tag);
                this._filterMenu.Items.Add(item);
            }

            this._filterMenu.Show(this._filterButton, 0, this._filterButton.Height);
        }

        private void ShowNodeMenu(TreeNode node, System.Drawing.Point location)
        {
            var tag = ((TextBoundary)node.Tag).TagName;

            this._nodeMenu.Items.Clear();

            // The root element is always displayed.
            var hide = new ToolStripMenuItem($"Masquer les éléments « {tag} »") { Enabled = node.Parent != null };
            hide.Click += (s, a) => ToggleTag(tag);
            this._nodeMenu.Items.Add(hide);

            var showAll = new ToolStripMenuItem("Tout afficher") { Enabled = this._hiddenTags.Count > 0 };
            showAll.Click += (s, a) => SetHiddenTags(new HashSet<string>(StringComparer.Ordinal));
            this._nodeMenu.Items.Add(showAll);

            this._nodeMenu.Items.Add(CreateTagAttributeMenu(tag));

            this._nodeMenu.Show(this.treeView, location);
        }

        private void ToggleTag(string tag)
        {
            var tags = new HashSet<string>(this._hiddenTags, StringComparer.Ordinal);
            if (!tags.Remove(tag))
            {
                tags.Add(tag);
            }
            SetHiddenTags(tags);
        }

        /// <summary>
        ///     Hides these elements in the current type of document.
        /// </summary>
        private void SetHiddenTags(HashSet<string> tags)
        {
            var root = this._rootNode;
            if (root == null)
            {
                return;
            }

            this._hiddenTags = tags;
            Main.SaveHiddenTags(root.TagName, tags);
            UpdateFilterButtonText();
            UpdateUserInterface();
        }

        private void StartWorker(DoWorkEventHandler work)
        {
            var backgroundWorker = new BackgroundWorker();
            backgroundWorker.DoWork += work;
            backgroundWorker.RunWorkerCompleted += BackgroundWorker_Completed;
            this._workerIsRunning = true;
            backgroundWorker.RunWorkerAsync();
        }

        private void BackgroundWorker_Completed(object sender, RunWorkerCompletedEventArgs e)
        {
            // Released here so that a failing worker cannot block the following ones.
            this._workerIsRunning = false;

            if (e.Error != null)
            {
                _logger.Warning(e.Error, e.Error.Message);
            }

            // The type of document may have changed, or there may be no valid document anymore.
            UpdateFilterButtonText();
            UpdateAttributeButtonText();

            if (this._refreshPending)
            {
                this._refreshPending = false;
                UpdateUserInterface();
            }
        }

        /// <summary>
        ///     Background worker method to do the user interface updated.
        /// </summary>
        /// <param name="sender">The background worker object.</param>
        /// <param name="e">The event arguments.</param>
        private void BackgroundWorker_UpdateUserInterfaceDoWork(object sender, DoWorkEventArgs e)
        {
            // Before anything changes the tree on display.
            if (this.treeView.InvokeRequired)
            {
                this.treeView.Invoke(new SaveTreeStateDelegate(SaveTreeState));
            }
            else
            {
                SaveTreeState();
            }

            this._rootNode = null;
            this._profile = null;
            this._hiddenTags = new HashSet<string>(StringComparer.Ordinal);

            if (this.ButtonToggle.InvokeRequired)
            {
                this.ButtonToggle.Invoke(new EnableToggleButtonDelegate(EnableToggleButton), false);
            }
            else
            {
                EnableToggleButton(false);
            }

            if (this.treeView.InvokeRequired)
            {
                this.treeView.Invoke(new SetTreeviewVisibilityDelegate(SetTreeviewVisibility), false);
            }
            else
            {
                SetTreeviewVisibility(false);
            }

            if (this.LabelStatus.InvokeRequired)
            {
                this.LabelStatus.Invoke(new SetStatusLabelTextDelegate(SetStatusLabelText), "Parsing the document");
            }
            else
            {
                SetStatusLabelText("Parsing the document");
            }

            this._parsedPath = GetCurrentPath();

            // Do validations.
            NppXmlNode root;
            if (!NppXmlNode.TryParse(GetDocumentText(PluginBase.GetCurrentScintilla()), _logger, out root))
            {
                if (this.LabelStatus.InvokeRequired)
                {
                    this.LabelStatus.Invoke(new SetStatusLabelTextDelegate(SetStatusLabelText), "Document is not valid.");
                }
                else
                {
                    SetStatusLabelText("Document is not valid.");
                }

                return;
            }

            this._profile = AttributeProfile.Load(root);
            this._hiddenTags = new HashSet<string>(Main.LoadHiddenTags(root.TagName), StringComparer.Ordinal);
            this._rootNode = root;

            if (this.treeView.InvokeRequired)
            {
                this.treeView.Invoke(new ClearNodesDelegate(ClearNodes));
            }
            else
            {
                ClearNodes();
            }

            if (this.treeView.InvokeRequired)
            {
                this.treeView.Invoke(new AddNodeToTreeViewDelegate(AddNodeToTreeView), GenerateTreeNode(this._rootNode));
            }
            else
            {
                this.treeView.Nodes.Add(GenerateTreeNode(this._rootNode));
            }

            // Add the rest of the nodes.
            var treeNode = this.treeView.Nodes[0];
            AddNode(this._rootNode, treeNode);

            // Finish up the operation.
            if (this.treeView.InvokeRequired)
            {
                this.treeView.Invoke(new ExpandTreeViewDelegate(ShowInitialTreeView));
            }
            else
            {
                ShowInitialTreeView();
            }

            if (this.LabelStatus.InvokeRequired)
            {
                this.LabelStatus.Invoke(new SetStatusLabelTextDelegate(SetStatusLabelText), string.Empty);
            }
            else
            {
                SetStatusLabelText(string.Empty);
            }

            if (this.ButtonToggle.InvokeRequired)
            {
                this.ButtonToggle.Invoke(new EnableToggleButtonDelegate(EnableToggleButton), true);
            }
            else
            {
                EnableToggleButton(true);
            }
        }

        /// <summary>
        ///     Background worker method to do the user interface updated.
        /// </summary>
        /// <param name="sender">The background worker object.</param>
        /// <param name="e">The event arguments.</param>
        private void BackgroundWorker_ToggleTreeViewDoWork(object sender, DoWorkEventArgs e)
        {
            if (this._expanded)
            {
                if (this.treeView.InvokeRequired)
                {
                    this.treeView.Invoke(new CollapseTreeViewDelegate(CollapseTreeView));
                }
                else
                {
                    CollapseTreeView();
                }
            }
            else
            {
                if (this.treeView.InvokeRequired)
                {
                    this.treeView.Invoke(new ExpandTreeViewDelegate(ExpandTreeView));
                }
                else
                {
                    ExpandTreeView();
                }
            }
        }

        /// <summary>
        ///     Background worker method to do the user selects text.
        /// </summary>
        /// <param name="sender">The background worker object.</param>
        /// <param name="e">The event arguments.</param>
        private void BackgroundWorker_SetNodeSelectionDoWork(object sender, DoWorkEventArgs e)
        {
            // Highlight the text.
            var currentScintilla = PluginBase.GetCurrentScintilla();

            var selectionStartPos = (int)Win32.SendMessage(currentScintilla, SciMsg.SCI_GETSELECTIONSTART, 0, 0);
            var selectionStartLine =
                (int)Win32.SendMessage(currentScintilla, SciMsg.SCI_LINEFROMPOSITION, selectionStartPos, 0);
            var selectionStartPosInLine =
                (int)Win32.SendMessage(currentScintilla, SciMsg.SCI_GETCOLUMN, selectionStartPos, 0);

            // No tree when the current document could not be parsed.
            var node = this._rootNode?.FindNppXmlNodeByLine(selectionStartLine, selectionStartPosInLine);

            if (null != node)
            {
                if (this.treeView.InvokeRequired)
                {
                    this.treeView.Invoke(new SetTreeviewSelectionDelegate(SetTreeviewSelection), node.Id.ToString());
                }
                else
                {
                    SetTreeviewSelection(node.Id.ToString());
                }
            }
        }

        /// <summary>
        ///     Clear the treeview nodes.
        /// </summary>
        private void ClearNodes()
        {
            this.treeView.Nodes.Clear();
        }

        /// <summary>
        ///     Method to add a npp xml node to a tree node.
        /// </summary>
        /// <param name="inXmlNode">The npp xml node.</param>
        /// <param name="inTreeNode">The tree node.</param>
        private void AddNode(NppXmlNode inXmlNode, TreeNode inTreeNode)
        {
            if (!inXmlNode.HasChildNodes)
            {
                return;
            }
            foreach (var xNode in inXmlNode.ChildNodes)
            {
                // A hidden element is skipped together with its children.
                if (this._hiddenTags.Contains(xNode.TagName))
                {
                    continue;
                }

                var treeNode = GenerateTreeNode(xNode);
                if (this.treeView.InvokeRequired)
                {
                    this.treeView.Invoke(new AddNodeToNodeDelegate(AddNodeToNode), treeNode, inTreeNode);
                }
                else
                {
                    AddNodeToNode(treeNode, inTreeNode);
                }
                AddNode(xNode, treeNode);
            }
        }

        /// <summary>
        ///     Method to add a node to the tree view.
        /// </summary>
        /// <param name="treeNode">The node to add.</param>
        private void AddNodeToTreeView(TreeNode treeNode)
        {
            this.treeView.Nodes.Add(treeNode);
        }

        /// <summary>
        ///     Remembers the state of the tree on display for its file.
        /// </summary>
        private void SaveTreeState()
        {
            PersistTreeState();
            this._displayedPath = null;
        }

        /// <summary>
        ///     Displays a freshly built tree: as it was left if its file has already been displayed,
        ///     otherwise collapsed or expanded according to the setting.
        /// </summary>
        private void ShowInitialTreeView()
        {
            // The type of document may have changed.
            UpdateAttributeButtonText();
            this._displayedPath = this._parsedPath;

            TreeState state;
            if (this._treeStates.TryGet(this._displayedPath, out state))
            {
                this.treeView.ShowNodeToolTips = true;
                this.treeView.Visible = true;
                state.ApplyTo(this.treeView);
                SetToggleState(state.AllExpanded);
                return;
            }

            if (!this._startCollapsed)
            {
                ExpandTreeView();
                return;
            }

            CollapseTreeView();
            // Keep the first level visible.
            this.treeView.Nodes[0].Expand();
            this.treeView.Visible = true;
        }

        /// <summary>
        ///     Method to expand the tree view.
        /// </summary>
        private void ExpandTreeView()
        {
            this.treeView.ShowNodeToolTips = true;
            this.treeView.ExpandAll();
            this.treeView.Nodes[0].EnsureVisible();
            this.treeView.Visible = true;

            SetToggleState(true);
        }

        /// <summary>
        ///     Method to collapse the tree view.
        /// </summary>
        private void CollapseTreeView()
        {
            this.treeView.ShowNodeToolTips = true;
            this.treeView.CollapseAll();
            this.treeView.Nodes[0].EnsureVisible();

            SetToggleState(false);
        }

        /// <summary>
        ///     Sets what the toggle button will do next.
        /// </summary>
        private void SetToggleState(bool expanded)
        {
            this._expanded = expanded;
            this.ButtonToggle.Image = expanded ? Resources.toggle : Resources.toggle_expand;
            this.TooltipButtonToogle.SetToolTip(this.ButtonToggle,
                expanded ? "Collapse treeview" : "Expand treeview");
        }

        /// <summary>
        /// Method to set the label status text.
        /// </summary>
        /// <param name="text">The text.</param>
        private void SetStatusLabelText(string text)
        {
            this.LabelStatus.Text = text;
        }

        /// <summary>
        /// Method to set the label visibility.
        /// </summary>
        /// <param name="visible">The visibility.</param>
        private void SetTreeviewVisibility(bool visible)
        {
            this.treeView.Visible = visible;
        }

        /// <summary>
        /// Method to enable the toggle button.
        /// </summary>
        /// <param name="enable">Flag with the enable value.</param>
        private void EnableToggleButton(bool enable)
        {
            this.ButtonToggle.Enabled = enable;
        }

        /// <summary>
        /// Selects the treenode in the treeview.
        /// </summary>
        /// <param name="id">The node id</param>
        private void SetTreeviewSelection(string id)
        {
            var matches = this.treeView.Nodes.Find(id, true);
            if (matches.Length == 0)
            {
                // The element under the cursor is hidden.
                return;
            }
            this.treeView.SelectedNode = matches[0];
            this.treeView.Focus();
        }

        /// <summary>
        ///     Method to handle the tree node click.
        /// </summary>
        /// <param name="sender">The treeview.</param>
        /// <param name="e">The event arguments.</param>
        private void TreeView_NodeMouseClick(object sender, TreeNodeMouseClickEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                ShowNodeMenu(e.Node, e.Location);
                return;
            }

            var textBoundary = (TextBoundary)e.Node.Tag;

            // Highlight the text.
            var currentScintilla = PluginBase.GetCurrentScintilla();

            var startLineStartPos = (int)Win32.SendMessage(currentScintilla, SciMsg.SCI_POSITIONFROMLINE,
                textBoundary.StartNodePosition.LineNumber, 0);
            var endLineStartPos = (int)Win32.SendMessage(currentScintilla, SciMsg.SCI_POSITIONFROMLINE,
                textBoundary.EndNodePosition.LineNumber, 0);

            var startLine = textBoundary.StartNodePosition.LineNumber;

            // Unfold the first line if it is hidden.
            Win32.SendMessage(currentScintilla, SciMsg.SCI_ENSUREVISIBLE, startLine, 0);

            // Anchor at the end and caret at the start: the view follows the first line of the element.
            Win32.SendMessage(currentScintilla, SciMsg.SCI_SETSEL,
                endLineStartPos + textBoundary.EndNodePosition.LinePosition,
                startLineStartPos + textBoundary.StartNodePosition.LinePosition);

            // Put that first line at the top of the view.
            var visibleLine = (int)Win32.SendMessage(currentScintilla, SciMsg.SCI_VISIBLEFROMDOCLINE, startLine, 0);
            Win32.SendMessage(currentScintilla, SciMsg.SCI_SETFIRSTVISIBLELINE, visibleLine, 0);
        }

        /// <summary>
        ///     Method to handle the toggle button click.
        /// </summary>
        /// <param name="sender">The button.</param>
        /// <param name="e">The event arguments.</param>
        private void ButtonToggle_Click(object sender, EventArgs e)
        {
            if (this._workerIsRunning)
            {
                return;
            }

            StartWorker(BackgroundWorker_ToggleTreeViewDoWork);
        }

        #endregion

        #region PRIVATE STATIC METHODS

        private static string Describe(string[] attributes)
        {
            return attributes.Length == 0 ? "aucun" : string.Join(", ", attributes);
        }

        // A single ampersand would be read as a keyboard mnemonic.
        private static string EscapeMenuText(string text)
        {
            return text.Replace("&", "&&");
        }

        /// <summary>
        ///     Method to add a tree node to a parent tree node.
        /// </summary>
        /// <param name="treeNode">The tree node to add.</param>
        /// <param name="parent">The parent tree node.</param>
        private static void AddNodeToNode(TreeNode treeNode, TreeNode parent)
        {
            parent.Nodes.Add(treeNode);
        }

        /// <summary>
        ///     Method to get the text from the Scintilla component.
        /// </summary>
        /// <param name="currentScintilla">The current Scintilla.</param>
        /// <returns>The document text.</returns>
        private static string GetDocumentText(IntPtr currentScintilla)
        {
            var length = (int)Win32.SendMessage(currentScintilla, SciMsg.SCI_GETLENGTH, 0, 0) + 1;
            var sb = new byte[length];

            unsafe
            {
                fixed (byte* p = sb)
                {
                    var ptr = (IntPtr)p;
                    Win32.SendMessage(currentScintilla, SciMsg.SCI_GETTEXT, length, ptr);
                }

                return Encoding.UTF8.GetString(sb).TrimEnd('\0');
            }
        }

        /// <summary>
        ///     Gets the path of the current document (its tab name when it has never been saved).
        /// </summary>
        private static string GetCurrentPath()
        {
            var path = new StringBuilder(Win32.MAX_PATH);
            Win32.SendMessage(PluginBase.nppData._nppHandle, NppMsg.NPPM_GETFULLCURRENTPATH, Win32.MAX_PATH, path);
            return path.ToString();
        }

        /// <summary>
        /// Method to generate a treenode from a npp tree node.
        /// </summary>
        /// <param name="node">The npp tree node.</param>
        /// <returns>The tree node.</returns>
        private TreeNode GenerateTreeNode(NppXmlNode node)
        {
            // The name is the key.
            var treeNode = new TreeNode { Name = node.Id.ToString() };
            SetLabel(treeNode,
                new TextBoundary(node.StartPosition, node.EndPosition, node.Id, node.TagName) { Source = node },
                this._profile);
            return treeNode;
        }

        /// <summary>
        ///     Sets the label of a tree node from the attributes its element displays.
        /// </summary>
        private static void SetLabel(TreeNode treeNode, TextBoundary boundary, AttributeProfile profile)
        {
            boundary.LabelParts = boundary.Source.GetLabelParts(profile.For(boundary.TagName));
            // The tag is a struct: assigned once complete.
            treeNode.Tag = boundary;
            treeNode.Text = string.Concat(boundary.LabelParts.Select(x => x.Text));
            treeNode.ToolTipText = treeNode.Text;
        }

        #endregion

        #region PRIVATE DELEGATES

        private delegate void SaveTreeStateDelegate();

        private delegate void ClearNodesDelegate();

        private delegate void AddNodeToTreeViewDelegate(TreeNode treeNode);

        private delegate void AddNodeToNodeDelegate(TreeNode treeNode, TreeNode parent);

        private delegate void ExpandTreeViewDelegate();

        private delegate void CollapseTreeViewDelegate();

        private delegate void SetTreeviewVisibilityDelegate(bool visible);

        private delegate void SetStatusLabelTextDelegate(string text);

        private delegate void EnableToggleButtonDelegate(bool enable);

        private delegate void SetTreeviewSelectionDelegate(string id);

        #endregion
    }
}