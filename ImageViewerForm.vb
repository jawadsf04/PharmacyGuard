''' <summary>
''' Full-screen picture viewer: ◀ ▶ or arrow keys to move, mouse wheel / + - to zoom,
''' click the picture to switch between "fit to screen" and real size, Esc to close.
''' </summary>
Public Class ImageViewerForm
    Inherits Form

    Private ReadOnly _files As List(Of String)
    Private _index As Integer
    Private _zoom As Double = 0          ' 0 = fit to window
    Private _img As Image

    Private ReadOnly scroller As New Panel With {.Dock = DockStyle.Fill, .AutoScroll = True, .BackColor = Color.FromArgb(25, 25, 25)}
    Private ReadOnly pic As New PictureBox With {.SizeMode = PictureBoxSizeMode.Zoom, .BackColor = Color.FromArgb(25, 25, 25), .Cursor = Cursors.Hand}
    Private ReadOnly lblInfo As New Label With {.Dock = DockStyle.Fill, .ForeColor = Color.White, .TextAlign = ContentAlignment.MiddleCenter}

    Public Sub New(files As List(Of String), startIndex As Integer, Optional title As String = "")
        _files = files
        _index = Math.Max(0, Math.Min(startIndex, files.Count - 1))
        Text = If(title = "", "عرض الصورة", title)
        RightToLeft = RightToLeft.Yes
        RightToLeftLayout = True
        Font = New Font("Segoe UI", 11)
        BackColor = Color.FromArgb(25, 25, 25)
        WindowState = FormWindowState.Maximized
        StartPosition = FormStartPosition.CenterScreen
        KeyPreview = True

        Dim bar As New TableLayoutPanel With {.Dock = DockStyle.Bottom, .Height = 52, .ColumnCount = 7, .BackColor = Color.FromArgb(45, 45, 45)}
        For i = 0 To 6
            bar.ColumnStyles.Add(New ColumnStyle(If(i = 3, SizeType.Percent, SizeType.AutoSize), 100))
        Next
        Dim bPrev = BarButton("▶ السابقة")
        Dim bNext = BarButton("التالية ◀")
        Dim bIn = BarButton("🔍+")
        Dim bOut = BarButton("🔍−")
        Dim bFit = BarButton("ملء الشاشة")
        Dim bClose = BarButton("✖ إغلاق")
        bar.Controls.AddRange({bPrev, bNext, bFit, lblInfo, bOut, bIn, bClose})

        scroller.Controls.Add(pic)
        Controls.Add(scroller)
        Controls.Add(bar)

        AddHandler bPrev.Click, Sub() ShowAt(_index - 1)
        AddHandler bNext.Click, Sub() ShowAt(_index + 1)
        AddHandler bIn.Click, Sub() ZoomBy(1.25)
        AddHandler bOut.Click, Sub() ZoomBy(0.8)
        AddHandler bFit.Click, Sub() SetZoom(0)
        AddHandler bClose.Click, Sub() Close()
        AddHandler pic.Click, Sub() SetZoom(If(_zoom = 0, 1, 0))
        AddHandler scroller.Resize, Sub() Layout2()
        AddHandler MouseWheel, AddressOf Wheel
        AddHandler pic.MouseWheel, AddressOf Wheel
        AddHandler scroller.MouseWheel, AddressOf Wheel
        AddHandler KeyDown, AddressOf Keys_Down
        AddHandler Shown, Sub() ShowAt(_index)
    End Sub

    Private Shared Function BarButton(text As String) As Button
        Return New Button With {.Text = text, .AutoSize = True, .ForeColor = Color.White, .BackColor = Color.FromArgb(70, 70, 70),
                                .FlatStyle = FlatStyle.Flat, .Margin = New Padding(6, 8, 6, 8)}
    End Function

    Private Sub ShowAt(i As Integer)
        If _files.Count = 0 Then Return
        _index = (i + _files.Count) Mod _files.Count
        Dim old = _img
        pic.Image = Nothing
        old?.Dispose()
        Try
            Using fs As New IO.FileStream(_files(_index), IO.FileMode.Open, IO.FileAccess.Read)
                _img = New Bitmap(Image.FromStream(fs))
            End Using
        Catch
            _img = Nothing
        End Try
        pic.Image = _img
        SetZoom(0)
    End Sub

    Private Sub ZoomBy(f As Double)
        If _img Is Nothing Then Return
        Dim current = If(_zoom = 0, FitScale(), _zoom)
        SetZoom(Math.Max(0.1, Math.Min(8, current * f)))
    End Sub

    Private Sub SetZoom(z As Double)
        _zoom = z
        Layout2()
    End Sub

    Private Function FitScale() As Double
        If _img Is Nothing Then Return 1
        Return Math.Min(scroller.ClientSize.Width / _img.Width, scroller.ClientSize.Height / _img.Height)
    End Function

    ''' <summary>Sizes and centres the picture for the current zoom.</summary>
    Private Sub Layout2()
        If _img Is Nothing Then
            pic.Size = scroller.ClientSize
            lblInfo.Text = "تعذر فتح الصورة"
            Return
        End If
        Dim s = If(_zoom = 0, FitScale(), _zoom)
        Dim w = CInt(_img.Width * s), h = CInt(_img.Height * s)
        scroller.AutoScrollPosition = New Point(0, 0)
        pic.Size = New Size(w, h)
        pic.Location = New Point(Math.Max(0, (scroller.ClientSize.Width - w) \ 2), Math.Max(0, (scroller.ClientSize.Height - h) \ 2))
        lblInfo.Text = $"صورة {_index + 1} من {_files.Count}    {CInt(s * 100)}%    ({_img.Width}×{_img.Height})"
    End Sub

    Private Sub Wheel(sender As Object, e As MouseEventArgs)
        ZoomBy(If(e.Delta > 0, 1.15, 1 / 1.15))
        If TypeOf e Is HandledMouseEventArgs Then CType(e, HandledMouseEventArgs).Handled = True
    End Sub

    Private Sub Keys_Down(sender As Object, e As KeyEventArgs)
        Select Case e.KeyCode
            Case Keys.Escape : Close()
            Case Keys.Left : ShowAt(_index + 1)        ' right-to-left: left arrow = next
            Case Keys.Right : ShowAt(_index - 1)
            Case Keys.Add, Keys.Oemplus : ZoomBy(1.25)
            Case Keys.Subtract, Keys.OemMinus : ZoomBy(0.8)
            Case Keys.D0, Keys.NumPad0 : SetZoom(0)
            Case Else : Return
        End Select
        e.Handled = True
    End Sub

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        pic.Image = Nothing
        _img?.Dispose()
        MyBase.OnFormClosed(e)
    End Sub
End Class
