using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IglesiaBackend.Features.Members;

/// <summary>
/// Controlador del directorio de miembros con paginación en servidor, búsqueda, autocompletado y Carga Masiva Unificada.
/// Aplica permisos estrictos en servidor: Lider consulta su rama y agrega; Admin edita; SuperAdmin da de baja/reactiva.
/// </summary>
[ApiController]
[Route("api/members")]
[Authorize]
public class MemberController : ControllerBase
{
    private readonly MemberService _service;

    /// <summary>
    /// Inicializa el controlador inyectando el servicio concreto de miembros.
    /// </summary>
    public MemberController(MemberService service)
    {
        _service = service;
    }

    /// <summary>
    /// Lista los miembros visibles según el rol y la rama descendente del usuario autenticado.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var members = await _service.GetAllAsync();
        return Ok(members);
    }

    /// <summary>
    /// Lista miembros paginados en servidor aplicando búsqueda textual y filtros por estado, sede y cuenta vinculada.
    /// </summary>
    [HttpGet("paged")]
    public async Task<IActionResult> GetPaged(
        [FromQuery] string? search = null,
        [FromQuery] string? status = null,
        [FromQuery] int? structureId = null,
        [FromQuery] bool? hasUserAccount = null,
        [FromQuery] string sortBy = "name",
        [FromQuery] bool ascending = true,
        [FromQuery] int page = 1,
        [FromQuery] int? pageSize = null)
    {
        var result = await _service.GetPagedAsync(
            search,
            status,
            structureId,
            hasUserAccount,
            sortBy,
            ascending,
            page,
            pageSize);

        return Ok(result);
    }

    /// <summary>
    /// Busca miembros activos sin cuenta de acceso exigiendo al menos SEARCH_MIN_CHARS caracteres (Nuevo Usuario).
    /// </summary>
    [HttpGet("search-available")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> SearchAvailableForUser(
        [FromQuery] string q,
        [FromQuery] int? includeMemberId = null)
    {
        try
        {
            var matches = await _service.SearchAvailableForUserAsync(q, includeMemberId);
            return Ok(matches);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Retorna las categorías distintas registradas en ExtraData para el autocompletado autoalimentado en Flutter.
    /// </summary>
    [HttpGet("extra-data-categories")]
    public async Task<IActionResult> GetExtraDataCategories()
    {
        var categories = await _service.GetExtraDataCategoriesAsync();
        return Ok(categories);
    }

    /// <summary>
    /// Obtiene un miembro por ID validando que esté dentro del alcance jerárquico del usuario autenticado.
    /// </summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        try
        {
            var result = await _service.GetByIdAsync(id);
            return result == null ? NotFound() : Ok(result);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
    }

    /// <summary>
    /// Permite a cualquier usuario autenticado guardar sus propias preferencias visuales (ui_config) en ExtraData.
    /// </summary>
    [HttpPut("me/ui-config")]
    public async Task<IActionResult> UpdateMyUiConfig([FromBody] MemberUiConfigDto dto)
    {
        try
        {
            var success = await _service.UpdateMyUiConfigAsync(dto.UiConfig);
            return success ? NoContent() : NotFound();
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
    }

    /// <summary>
    /// Crea un nuevo miembro en el directorio (habilitado para SuperAdmin, Admin y Lider dentro de su rama).
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] MemberCreateUpdateDto dto)
    {
        try
        {
            var result = await _service.CreateAsync(dto);
            return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Actualiza los datos y cargos de un miembro existente (restringido a SuperAdmin y Admin).
    /// </summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Update(int id, [FromBody] MemberCreateUpdateDto dto)
    {
        try
        {
            var success = await _service.UpdateAsync(id, dto);
            return success ? NoContent() : NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Da de baja lógica a un miembro y desactiva su cuenta de usuario vinculada (exclusivo de SuperAdmin).
    /// </summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Delete(int id)
    {
        var success = await _service.DeleteAsync(id);
        return success ? NoContent() : NotFound();
    }

    /// <summary>
    /// Alterna el estado activo/inactivo de un miembro sincronizando la desactivación del usuario (exclusivo de SuperAdmin).
    /// </summary>
    [HttpPost("{id:int}/toggle-status")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> ToggleStatus(int id)
    {
        try
        {
            var success = await _service.ToggleStatusAsync(id);
            return success ? NoContent() : NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Ejecuta Carga Masiva Unificada retornando conteos, contraseñas temporales y texto listo para archivo .txt.
    /// </summary>
    [HttpPost("bulk-upload")]
    [HttpPost("{id:int}/bulk-upload")]
    public async Task<IActionResult> BulkUpload([FromBody] MemberBulkDto bulkDto, int? id = null)
    {
        if (bulkDto == null || bulkDto.Members == null || bulkDto.Members.Count == 0)
            return BadRequest(new { message = "El archivo no contiene miembros válidos." });

        try
        {
            var result = await _service.BulkUpsertAsync(bulkDto);
            return Ok(result);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}